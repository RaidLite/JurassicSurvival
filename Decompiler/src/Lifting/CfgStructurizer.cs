using System.Text.RegularExpressions;
using static System.StringComparison;
using static System.Text.RegularExpressions.RegexOptions;

namespace Decompiler.Lifting;

public static class CfgStructurizer
{
    private const int MaxPasses = 256;
    private const int MaxInlineReturnStmts = 4;

    private static readonly Regex GotoLocRegex = new(@"\bgoto (loc_\d+)\b", Compiled);
    private static readonly Regex IfGotoRegex = new(@"^if \((.+)\) goto (loc_\d+);$", Compiled);
    private static readonly Regex GotoOnlyRegex = new(@"^goto (loc_\d+);$", Compiled);

    private abstract record Node;
    private sealed record Stmt(string Text) : Node;
    private sealed record IfNode(string Cond, List<Node> Then, List<Node>? Else) : Node;
    private sealed record DoWhileNode(string Cond, List<Node> Body) : Node;

    public static List<string> Structurize(List<string> rawLines, string baseIndent)
    {
        var nodes = rawLines
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .Select<string, Node>(l => new Stmt(l))
            .ToList();

        bool changed;
        var pass = 0;
        do
        {
            changed = Cleanup(nodes)
                      || InlineReturnGotos(nodes)
                      || TryFoldAndSkipGuard(nodes)
                      || TryInlineSingleUseReturnBlock(nodes)
                      || TryInlineSmallReturnBlocks(nodes)
                      || TryFoldSharedTailIf(nodes)
                      || MergeOrGotos(nodes)
                      || TryFoldDoWhile(nodes)
                      || TryFoldIfElseIfElse(nodes)
                      || TryFoldIfElse(nodes)
                      || TryFoldIf(nodes)
                      || TryFoldTailMergedIf(nodes)
                      || TryFoldIfEarlyReturn(nodes)
                      || TrySimplifyIfNodes(nodes)
                      || TryFoldSingleStmtIfReturn(nodes)
                      || TryMergeNestedIfs(nodes);
            pass++;
        } while (changed && pass < MaxPasses);

        List<string> output = [];
        Render(nodes, baseIndent, 0, output);
        return output;
    }

    private static bool Cleanup(List<Node> nodes)
    {
        var changed = false;

        var used = new HashSet<string>(StringComparer.Ordinal);
        CollectAllGotoTargets(nodes, used);

        if (nodes.RemoveAll(n => n is Stmt s && IsLabel(s.Text) && !used.Contains(s.Text[..^1])) > 0)
            changed = true;

        var dead = false;
        var removedDead = nodes.RemoveAll(n =>
        {
            if (n is Stmt s && IsLabel(s.Text))
            {
                dead = false;
                return false;
            }
            if (dead) return true;
            if (n is Stmt st && (IsReturn(st.Text) || GotoOnlyRegex.IsMatch(st.Text)))
                dead = true;
            return false;
        });
        if (removedDead > 0) changed = true;

        for (var i = nodes.Count - 2; i >= 0; i--)
        {
            if (i + 1 >= nodes.Count) continue;
            if (nodes[i] is not Stmt cur || nodes[i + 1] is not Stmt next) continue;

            var mIf = IfGotoRegex.Match(cur.Text);
            var mGoto = GotoOnlyRegex.Match(cur.Text);
            if ((mIf.Success && next.Text == mIf.Groups[2].Value + ":") ||
                (mGoto.Success && next.Text == mGoto.Groups[1].Value + ":") ||
                (mIf.Success && next.Text == $"goto {mIf.Groups[2].Value};"))
            {
                nodes.RemoveAt(i);
                changed = true;
            }
        }
        
        for (var i = 0; i < nodes.Count - 1; i++)
        {
            if (nodes[i] is not Stmt a || nodes[i + 1] is not Stmt b) continue;
            if (!IsLabel(a.Text) || !IsLabel(b.Text)) continue;

            var oldLbl = a.Text[..^1];
            var newLbl = b.Text[..^1];
            nodes.RemoveAt(i);
            RenameLabelTargets(nodes, oldLbl, newLbl);
            return true;
        }

        
        foreach (var node in nodes)
        {
            if (node is IfNode iff)
            {
                changed |= Cleanup(iff.Then);
                if (iff.Else != null) changed |= Cleanup(iff.Else);
            }
            else if (node is DoWhileNode dw)
            {
                changed |= Cleanup(dw.Body);
            }
        }

        return changed;
    }

    private static bool InlineReturnGotos(List<Node> nodes)
    {
        HashSet<string> returnLabels = new(StringComparer.Ordinal);
        for (var i = 0; i < nodes.Count - 1; i++)
        {
            if (nodes[i] is not Stmt { Text: var lt } || !IsLabel(lt)) continue;
            for (var j = i + 1; j < nodes.Count; j++)
            {
                if (nodes[j] is Stmt { Text: var nt } && IsLabel(nt)) continue;
                if (nodes[j] is Stmt { Text: "return;" })
                    returnLabels.Add(lt[..^1]);
                break;
            }
        }

        return returnLabels.Count > 0 && ReplaceReturnGotos(nodes, returnLabels);
    }

    private static bool ReplaceReturnGotos(List<Node> nodes, HashSet<string> returnLabels)
    {
        var changed = false;
        for (var i = 0; i < nodes.Count; i++)
        {
            switch (nodes[i])
            {
                case Stmt s:
                {
                    var mGoto = GotoOnlyRegex.Match(s.Text);
                    if (mGoto.Success && returnLabels.Contains(mGoto.Groups[1].Value))
                    {
                        nodes[i] = new Stmt("return;");
                        changed = true;
                        break;
                    }
                    var mIf = IfGotoRegex.Match(s.Text);
                    if (mIf.Success && returnLabels.Contains(mIf.Groups[2].Value))
                    {
                        nodes[i] = new IfNode(mIf.Groups[1].Value, [new Stmt("return;")], null);
                        changed = true;
                    }
                    break;
                }
                case IfNode iff:
                    changed |= ReplaceReturnGotos(iff.Then, returnLabels);
                    if (iff.Else != null) changed |= ReplaceReturnGotos(iff.Else, returnLabels);
                    break;
                case DoWhileNode dw:
                    changed |= ReplaceReturnGotos(dw.Body, returnLabels);
                    break;
            }
        }
        return changed;
    }

    private static bool TryFoldAndSkipGuard(List<Node> nodes)
    {
        for (var i = 0; i < nodes.Count - 3; i++)
        {
            if (nodes[i] is not Stmt s1 || nodes[i + 1] is not Stmt s2 || nodes[i + 2] is not Stmt sFail)
                continue;

            var m1 = IfGotoRegex.Match(s1.Text);
            var m2 = IfGotoRegex.Match(s2.Text);
            if (!m1.Success || !m2.Success || !IsLabel(sFail.Text)) continue;

            var lFail = m1.Groups[2].Value;
            var lOk = m2.Groups[2].Value;
            if (lFail == lOk || sFail.Text != lFail + ":") continue;

            var okIdx = FindLabel(nodes, i + 3, lOk);
            if (okIdx <= i + 3) continue;

            var body = nodes.GetRange(i + 3, okIdx - (i + 3));
            if (HasLabel(body) || HasGoto(body)) continue;
            if (CountGotosExcept(nodes, lFail, i, okIdx) > 0) continue;

            var combined = $"{WrapIfNeeded(m1.Groups[1].Value)} || {WrapIfNeeded(Negate(m2.Groups[1].Value))}";
            var keepOk = CountGotosExcept(nodes, lOk, i, okIdx) > 0;
            nodes.RemoveRange(i, okIdx - i + 1);
            nodes.Insert(i, new IfNode(combined, body, null));
            if (keepOk) nodes.Insert(i + 1, new Stmt(lOk + ":"));
            return true;
        }
        return false;
    }

    private static bool TryInlineSingleUseReturnBlock(List<Node> nodes)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            if (nodes[i] is not Stmt { Text: var lt } || !IsLabel(lt)) continue;
            var label = lt[..^1];
            if (CountGotosAll(nodes, label) != 1) continue;

            var endIdx = FindReturnBlockEnd(nodes, i + 1);
            if (endIdx < 0) continue;

            var block = nodes.GetRange(i + 1, endIdx - i);
            if (HasLabel(block) || HasGoto(block)) continue;

            var srcIdx = FindSingleIfGotoIndex(nodes, label);
            if (srcIdx < 0 || srcIdx > i) continue;

            var m = IfGotoRegex.Match(((Stmt)nodes[srcIdx]).Text);
            if (!m.Success) continue;

            var cloned = CloneList(block);
            nodes[srcIdx] = new IfNode(m.Groups[1].Value, cloned, null);
            nodes.RemoveRange(i, endIdx - i + 1);
            return true;
        }
        return false;
    }

    private static bool TryInlineSmallReturnBlocks(List<Node> nodes)
    {
        var blocks = new Dictionary<string, List<Node>>(StringComparer.Ordinal);
        for (var i = 0; i < nodes.Count; i++)
        {
            if (nodes[i] is not Stmt { Text: var lt } || !IsLabel(lt)) continue;
            var endIdx = FindReturnBlockEnd(nodes, i + 1);
            if (endIdx < 0) continue;

            var count = endIdx - i;
            if (count > MaxInlineReturnStmts) continue;

            var block = nodes.GetRange(i + 1, count);
            if (HasLabel(block) || HasGoto(block)) continue;

            blocks[lt[..^1]] = block;
        }

        if (blocks.Count == 0) return false;
        return ReplaceSmallReturnGotos(nodes, blocks);
    }

    private static bool ReplaceSmallReturnGotos(List<Node> nodes, Dictionary<string, List<Node>> blocks)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            if (nodes[i] is not Stmt s) continue;
            var mGoto = GotoOnlyRegex.Match(s.Text);
            if (!mGoto.Success) continue;
            var label = mGoto.Groups[1].Value;
            if (!blocks.TryGetValue(label, out var block)) continue;

            nodes.RemoveAt(i);
            nodes.InsertRange(i, CloneList(block));
            return true;
        }
        return false;
    }

    private static bool TryFoldSharedTailIf(List<Node> nodes)
    {
        for (var i = 0; i < nodes.Count - 4; i++)
        {
            if (nodes[i] is not Stmt s1 || nodes[i + 1] is not Stmt s2 || nodes[i + 2] is not Stmt s3)
                continue;

            var m1 = IfGotoRegex.Match(s1.Text);
            var m2 = IfGotoRegex.Match(s2.Text);
            var m3 = GotoOnlyRegex.Match(s3.Text);
            if (!m1.Success || !m2.Success || !m3.Success) continue;

            var lThen = m1.Groups[2].Value;
            var lEnd = m2.Groups[2].Value;
            var lMid = m3.Groups[1].Value;
            if (lThen == lEnd || lThen == lMid || lEnd == lMid) continue;

            var thenIdx = FindLabel(nodes, i + 3, lThen);
            var midIdx = FindLabel(nodes, thenIdx + 1, lMid);
            var endIdx = FindLabel(nodes, midIdx + 1, lEnd);
            if (thenIdx != i + 3 || midIdx <= thenIdx || endIdx <= midIdx) continue;

            var firstPart = nodes.GetRange(thenIdx + 1, midIdx - thenIdx - 1);
            var sharedPart = nodes.GetRange(midIdx + 1, endIdx - midIdx - 1);
            if (HasLabel(firstPart) || HasGoto(firstPart) ||
                HasLabel(sharedPart) || HasGoto(sharedPart))
                continue;
            if (CountGotosExcept(nodes, lThen, i, endIdx) > 0 ||
                CountGotosExcept(nodes, lMid, i, endIdx) > 0)
                continue;

            var thenBody = CloneList(firstPart);
            thenBody.AddRange(CloneList(sharedPart));

            var elseIfNode = new IfNode(Negate(m2.Groups[1].Value), CloneList(sharedPart), null);
            var keepEnd = CountGotosExcept(nodes, lEnd, i, endIdx) > 0;

            nodes.RemoveRange(i, endIdx - i + 1);
            nodes.Insert(i, new IfNode(m1.Groups[1].Value, thenBody, [elseIfNode]));
            if (keepEnd) nodes.Insert(i + 1, new Stmt(lEnd + ":"));
            return true;
        }
        return false;
    }

    private static bool MergeOrGotos(List<Node> nodes)
    {
        var changed = false;
        for (var i = nodes.Count - 2; i >= 0; i--)
        {
            if (i + 1 >= nodes.Count) continue;
            if (nodes[i] is not Stmt s1 || nodes[i + 1] is not Stmt s2) continue;

            var m1 = IfGotoRegex.Match(s1.Text);
            var m2 = IfGotoRegex.Match(s2.Text);
            if (!m1.Success || !m2.Success) continue;
            if (m1.Groups[2].Value != m2.Groups[2].Value) continue;

            var combined = $"{WrapIfNeeded(m1.Groups[1].Value)} || {WrapIfNeeded(m2.Groups[1].Value)}";
            nodes[i] = new Stmt($"if ({combined}) goto {m1.Groups[2].Value};");
            nodes.RemoveAt(i + 1);
            changed = true;
        }
        return changed;
    }

    private static bool TryFoldDoWhile(List<Node> nodes)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            if (nodes[i] is not Stmt { Text: var lt } || !IsLabel(lt)) continue;
            var label = lt[..^1];

            for (var j = i + 1; j < nodes.Count; j++)
            {
                if (nodes[j] is not Stmt { Text: var jt }) continue;
                var m = IfGotoRegex.Match(jt);
                if (!m.Success || m.Groups[2].Value != label) continue;

                var body = nodes.GetRange(i + 1, j - i - 1);
                if (HasLabel(body) || HasGoto(body) || CountGotosExcept(nodes, label, i, j) > 0)
                    continue;

                nodes.RemoveRange(i, j - i + 1);
                nodes.Insert(i, new DoWhileNode(m.Groups[1].Value, body));
                return true;
            }
        }
        return false;
    }
    
        private static bool TryFoldIfElseIfElse(List<Node> nodes)
    {
        for (var i = 0; i < nodes.Count - 2; i++)
        {
            if (nodes[i] is not Stmt { Text: var t1 } || nodes[i + 1] is not Stmt { Text: var t2 })
                continue;

            var m1 = IfGotoRegex.Match(t1);
            var m2 = IfGotoRegex.Match(t2);
            if (!m1.Success || !m2.Success) continue;

            var cond1 = m1.Groups[1].Value;
            var l1 = m1.Groups[2].Value;
            var cond2 = m2.Groups[1].Value;
            var l2 = m2.Groups[2].Value;
            if (l1 == l2) continue;

            var idx1 = FindLabel(nodes, i + 2, l1);
            var idx2 = FindLabel(nodes, idx1 + 1, l2);
            if (idx1 <= i + 2 || idx2 <= idx1 + 1) continue;

            if (nodes[idx1 - 1] is not Stmt { Text: var j1 } ||
                nodes[idx2 - 1] is not Stmt { Text: var j2 })
                continue;

            var mj1 = GotoOnlyRegex.Match(j1);
            var mj2 = GotoOnlyRegex.Match(j2);
            if (!mj1.Success || !mj2.Success) continue;

            var lEnd = mj1.Groups[1].Value;
            if (lEnd != mj2.Groups[1].Value || lEnd == l1 || lEnd == l2) continue;

            var endIdx = FindLabel(nodes, idx2 + 1, lEnd);
            if (endIdx <= idx2) continue;

            var body0 = nodes.GetRange(i + 2, idx1 - i - 3);
            var body1 = nodes.GetRange(idx1 + 1, idx2 - idx1 - 2);
            var body2 = nodes.GetRange(idx2 + 1, endIdx - idx2 - 1);

            if (HasLabel(body0) || HasGoto(body0) ||
                HasLabel(body1) || HasGoto(body1) ||
                HasLabel(body2) || HasGoto(body2) ||
                CountGotosExcept(nodes, l1, i, endIdx) > 0 ||
                CountGotosExcept(nodes, l2, i, endIdx) > 0)
                continue;

            var keepEnd = CountGotosExcept(nodes, lEnd, i, endIdx) > 0;
            var elseIf = new IfNode(cond1, body1, body2.Count > 0 ? body2 : null);
            var root = new IfNode(Negate(cond2), body0, [elseIf]);

            nodes.RemoveRange(i, endIdx - i + 1);
            nodes.Insert(i, root);
            if (keepEnd) nodes.Insert(i + 1, new Stmt(lEnd + ":"));
            return true;
        }
        return false;
    }

    private static bool TryFoldIfElse(List<Node> nodes)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            if (nodes[i] is not Stmt { Text: var text }) continue;
            var m = IfGotoRegex.Match(text);
            if (!m.Success) continue;

            var cond = m.Groups[1].Value;
            var lElse = m.Groups[2].Value;
            var elseIdx = FindLabel(nodes, i + 1, lElse);
            if (elseIdx <= i + 1) continue;

            if (nodes[elseIdx - 1] is not Stmt { Text: var jt }) continue;
            var mEnd = GotoOnlyRegex.Match(jt);
            if (!mEnd.Success) continue;

            var lEnd = mEnd.Groups[1].Value;
            if (lEnd == lElse) continue;

            var endIdx = FindLabel(nodes, elseIdx + 1, lEnd);
            if (endIdx <= elseIdx) continue;

            var thenBody = nodes.GetRange(i + 1, elseIdx - i - 2);
            var elseBody = nodes.GetRange(elseIdx + 1, endIdx - elseIdx - 1);
            if (HasLabel(thenBody) || HasGoto(thenBody) ||
                HasLabel(elseBody) || HasGoto(elseBody) ||
                CountGotosExcept(nodes, lElse, i, endIdx) > 0)
                continue;

            var keepEnd = CountGotosExcept(nodes, lEnd, i, endIdx) > 0;
            nodes.RemoveRange(i, endIdx - i + 1);
            nodes.Insert(i, new IfNode(Negate(cond), thenBody, elseBody.Count > 0 ? elseBody : null));
            if (keepEnd) nodes.Insert(i + 1, new Stmt(lEnd + ":"));
            return true;
        }
        return false;
    }

    private static bool TryFoldIf(List<Node> nodes)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            if (nodes[i] is not Stmt { Text: var text }) continue;
            var m = IfGotoRegex.Match(text);
            if (!m.Success) continue;

            var cond = m.Groups[1].Value;
            var lEnd = m.Groups[2].Value;
            var endIdx = FindLabel(nodes, i + 1, lEnd);
            if (endIdx <= i + 1) continue;

            var body = nodes.GetRange(i + 1, endIdx - i - 1);
            if (HasLabel(body) || HasGoto(body)) continue;

            var keepEnd = CountGotosExcept(nodes, lEnd, i, endIdx) > 0;
            nodes.RemoveRange(i, endIdx - i + 1);
            nodes.Insert(i, new IfNode(Negate(cond), body, null));
            if (keepEnd) nodes.Insert(i + 1, new Stmt(lEnd + ":"));
            return true;
        }
        return false;
    }

    private static bool TryFoldTailMergedIf(List<Node> nodes)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            if (nodes[i] is not Stmt { Text: var text }) continue;
            var m = IfGotoRegex.Match(text);
            if (!m.Success) continue;

            var cond = m.Groups[1].Value;
            var lEnd = m.Groups[2].Value;
            var target = $"goto {lEnd};";

            for (var j = i + 1; j < nodes.Count; j++)
            {
                if (nodes[j] is not Stmt { Text: var jt } || jt != target) continue;
                var body = nodes.GetRange(i + 1, j - i - 1);
                if (body.Count == 0 || HasLabel(body) || HasGoto(body)) continue;

                nodes.RemoveRange(i, j - i + 1);
                nodes.Insert(i, new IfNode(Negate(cond), body, null));
                nodes.Insert(i + 1, new Stmt(target));
                return true;
            }
        }
        return false;
    }

    private static bool TryFoldIfEarlyReturn(List<Node> nodes)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            if (nodes[i] is not Stmt { Text: var text }) continue;
            var m = IfGotoRegex.Match(text);
            if (!m.Success) continue;

            var cond = m.Groups[1].Value;
            var targetLabel = m.Groups[2].Value;

            for (var j = i + 1; j < nodes.Count; j++)
            {
                if (nodes[j] is Stmt { Text: var jt } && IsLabel(jt)) break;
                if (nodes[j] is not Stmt { Text: var rt } || !IsReturn(rt)) continue;

                var body = nodes.GetRange(i + 1, j - i);
                if (HasLabel(body) || HasGoto(body)) break;

                nodes.RemoveRange(i, j - i + 1);
                nodes.Insert(i, new IfNode(Negate(cond), body, null));
                nodes.Insert(i + 1, new Stmt($"goto {targetLabel};"));
                return true;
            }
        }
        return false;
    }

    private static bool TrySimplifyIfNodes(List<Node> nodes)
    {
        var changed = false;
        for (var i = nodes.Count - 1; i >= 0; i--)
        {
            if (nodes[i] is not IfNode iff) continue;

            changed |= TrySimplifyIfNodes(iff.Then);
            if (iff.Else != null) changed |= TrySimplifyIfNodes(iff.Else);

            if (iff.Then.Count == 0 && iff.Else is { Count: > 0 })
            {
                nodes[i] = new IfNode(Negate(iff.Cond), iff.Else, null);
                changed = true;
            }
            else if (iff.Else is { Count: 0 })
            {
                nodes[i] = new IfNode(iff.Cond, iff.Then, null);
                changed = true;
            }
            else if (iff.Then.Count == 0 && iff.Else == null)
            {
                nodes.RemoveAt(i);
                changed = true;
            }
            else if (iff.Else == null && iff.Then is [Stmt { Text: var initText }] &&
                     initText.StartsWith("il2cpp_runtime_class_init(", Ordinal))
            {
                nodes.RemoveAt(i);
                changed = true;
            }
        }
        return changed;
    }

    private static bool TryFoldSingleStmtIfReturn(List<Node> nodes)
    {
        for (var i = 0; i < nodes.Count - 1; i++)
        {
            if (nodes[i] is not IfNode { Else: null, Then: [Stmt { Text: "return;" }] } iff)
                continue;

            var tail = nodes.GetRange(i + 1, nodes.Count - i - 1);
            if (tail.Count == 0 || HasLabel(tail) || HasGoto(tail))
                continue;

            if (tail.Count == 1 && tail[0] is Stmt { Text: "return;" })
            {
                nodes.RemoveAt(i);
                return true;
            }

            nodes.RemoveRange(i, nodes.Count - i);
            nodes.Insert(i, new IfNode(Negate(iff.Cond), tail, null));
            return true;
        }
        return false;
    }

    private static bool TryMergeNestedIfs(List<Node> nodes)
    {
        var changed = false;
        for (var i = 0; i < nodes.Count; i++)
        {
            if (nodes[i] is not IfNode iff) continue;
            if (iff.Else == null && iff.Then is [IfNode { Else: null } inner])
            {
                var combined = $"{WrapIfNeeded(iff.Cond)} && {WrapIfNeeded(inner.Cond)}";
                nodes[i] = new IfNode(combined, inner.Then, null);
                changed = true;
                i--;
                continue;
            }

            changed |= TryMergeNestedIfs(iff.Then);
            if (iff.Else != null) changed |= TryMergeNestedIfs(iff.Else);
        }
        return changed;
    }

    private static void Render(List<Node> nodes, string baseIndent, int depth, List<string> output)
    {
        var pad = baseIndent + new string(' ', depth * 4);
        var labelPad = baseIndent.Length >= 4 ? baseIndent[..^4] : string.Empty;

        foreach (var node in nodes)
        {
            switch (node)
            {
                case Stmt s:
                    output.Add(IsLabel(s.Text) ? labelPad + s.Text : pad + s.Text);
                    break;
                case IfNode iff:
                    RenderIf(iff, baseIndent, depth, pad, output, isElseIf: false);
                    break;
                case DoWhileNode dw:
                    output.Add($"{pad}do");
                    output.Add($"{pad}{{");
                    Render(dw.Body, baseIndent, depth + 1, output);
                    output.Add($"{pad}}} while ({dw.Cond});");
                    break;
            }
        }
    }

    private static void RenderIf(IfNode iff, string baseIndent, int depth, string pad, List<string> output, bool isElseIf)
    {
        output.Add(isElseIf ? $"{pad}else if ({iff.Cond})" : $"{pad}if ({iff.Cond})");
        output.Add($"{pad}{{");
        Render(iff.Then, baseIndent, depth + 1, output);
        output.Add($"{pad}}}");

        if (iff.Else == null) return;
        if (iff.Else is [IfNode nested])
        {
            RenderIf(nested, baseIndent, depth, pad, output, isElseIf: true);
            return;
        }

        output.Add($"{pad}else");
        output.Add($"{pad}{{");
        Render(iff.Else, baseIndent, depth + 1, output);
        output.Add($"{pad}}}");
    }

    private static int FindReturnBlockEnd(List<Node> nodes, int start)
    {
        for (var i = start; i < nodes.Count; i++)
        {
            if (nodes[i] is Stmt s && IsLabel(s.Text)) return -1;
            if (nodes[i] is Stmt rs && IsReturn(rs.Text)) return i;
        }
        return -1;
    }

    private static int FindSingleIfGotoIndex(List<Node> nodes, string label)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            if (nodes[i] is not Stmt s) continue;
            var m = IfGotoRegex.Match(s.Text);
            if (m.Success && m.Groups[2].Value == label) return i;
        }
        return -1;
    }

    private static List<Node> CloneList(List<Node> nodes) => nodes.Select(Clone).ToList();

    private static Node Clone(Node node) => node switch
    {
        Stmt s => new Stmt(s.Text),
        IfNode i => new IfNode(i.Cond, CloneList(i.Then), i.Else != null ? CloneList(i.Else) : null),
        DoWhileNode d => new DoWhileNode(d.Cond, CloneList(d.Body)),
        _ => node
    };

    private static bool IsLabel(string s) => s.StartsWith("loc_", Ordinal) && s.EndsWith(':');

    private static bool IsReturn(string s) => s.StartsWith("return", Ordinal) && s.EndsWith(';');

    private static int FindLabel(List<Node> nodes, int start, string label)
    {
        var target = label + ":";
        for (var i = start; i < nodes.Count; i++)
            if (nodes[i] is Stmt s && s.Text == target) return i;
        return -1;
    }

    private static void RenameLabelTargets(List<Node> nodes, string oldLabel, string newLabel)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            switch (nodes[i])
            {
                case Stmt s:
                {
                    var updated = GotoLocRegex.Replace(s.Text, m =>
                        m.Groups[1].Value == oldLabel ? $"goto {newLabel}" : m.Value);
                    if (updated != s.Text) nodes[i] = new Stmt(updated);
                    break;
                }
                case IfNode iff:
                    RenameLabelTargets(iff.Then, oldLabel, newLabel);
                    if (iff.Else != null) RenameLabelTargets(iff.Else, oldLabel, newLabel);
                    break;
                case DoWhileNode dw:
                    RenameLabelTargets(dw.Body, oldLabel, newLabel);
                    break;
            }
        }
    }

    
    private static void CollectAllGotoTargets(List<Node> nodes, HashSet<string> targets)
    {
        foreach (var node in nodes)
        {
            switch (node)
            {
                case Stmt s:
                    foreach (Match m in GotoLocRegex.Matches(s.Text))
                        targets.Add(m.Groups[1].Value);
                    break;
                case IfNode iff:
                    CollectAllGotoTargets(iff.Then, targets);
                    if (iff.Else != null) CollectAllGotoTargets(iff.Else, targets);
                    break;
                case DoWhileNode dw:
                    CollectAllGotoTargets(dw.Body, targets);
                    break;
            }
        }
    }

    private static bool HasLabel(List<Node> nodes) => nodes.Any(n => n switch
    {
        Stmt s => IsLabel(s.Text),
        IfNode i => HasLabel(i.Then) || (i.Else != null && HasLabel(i.Else)),
        DoWhileNode d => HasLabel(d.Body),
        _ => false
    });

    private static bool HasGoto(List<Node> nodes) => nodes.Any(n => n switch
    {
        Stmt s => GotoLocRegex.IsMatch(s.Text),
        IfNode i => HasGoto(i.Then) || (i.Else != null && HasGoto(i.Else)),
        DoWhileNode d => HasGoto(d.Body),
        _ => false
    });

    private static int CountGotosAll(List<Node> nodes, string label) => nodes.Sum(n => CountGotos(n, label));

    private static int CountGotosExcept(List<Node> nodes, string label, int skipStart, int skipEnd)
    {
        var count = 0;
        for (var i = 0; i < nodes.Count; i++)
        {
            if (i >= skipStart && i <= skipEnd) continue;
            count += CountGotos(nodes[i], label);
        }
        return count;
    }

    private static int CountGotos(Node node, string label) => node switch
    {
        Stmt s => GotoLocRegex.Matches(s.Text).Count(m => m.Groups[1].Value == label),
        IfNode i => i.Then.Sum(x => CountGotos(x, label)) + (i.Else?.Sum(x => CountGotos(x, label)) ?? 0),
        DoWhileNode d => d.Body.Sum(x => CountGotos(x, label)),
        _ => 0
    };

    private static string WrapIfNeeded(string s)
    {
        s = StripOuterParens(s.Trim());
        return HasTopLevelLogical(s) ? $"({s})" : s;
    }

    private static string Negate(string cond)
    {
        cond = StripOuterParens(cond.Trim());
        if (cond.StartsWith("!(", Ordinal) && cond.EndsWith(')') && WrapsWhole(cond[1..]))
            return StripOuterParens(cond[2..^1].Trim());
        if (cond.StartsWith('!') && !cond.StartsWith("!=", Ordinal) && IsSimpleAtom(cond[1..].Trim()))
            return cond[1..].Trim();

        var orParts = SplitTopLevel(cond, "||");
        if (orParts.Count > 1)
            return string.Join(" && ", orParts.Select(p => WrapIfNeeded(Negate(p))));

        var andParts = SplitTopLevel(cond, "&&");
        if (andParts.Count > 1)
            return string.Join(" || ", andParts.Select(p => WrapIfNeeded(Negate(p))));

        if (HasTopLevelTernary(cond)) return $"!({cond})";

        (string Op, string Inv)[] ops = [("==", "!="), ("!=", "=="), ("<=", ">"), (">=", "<"), ("<", ">="), (">", "<=")];
        foreach (var (op, inv) in ops)
        {
            var depth = 0;
            for (var i = 0; i <= cond.Length - op.Length; i++)
            {
                var c = cond[i];
                if (c == '(') depth++;
                else if (c == ')') depth--;
                else if (depth == 0 && cond.AsSpan(i, op.Length).SequenceEqual(op))
                {
                    if (op is "<" or ">" && i + 1 < cond.Length && cond[i + 1] == '=') continue;
                    if (op is "<" or ">" && i > 0 && cond[i - 1] is '<' or '>' or '!' or '=') continue;
                    return $"{cond[..i].Trim()} {inv} {cond[(i + op.Length)..].Trim()}";
                }
            }
        }
        return $"!({cond})";
    }

    private static List<string> SplitTopLevel(string s, string op)
    {
        List<string> parts = [];
        var depth = 0;
        var start = 0;
        for (var i = 0; i <= s.Length - op.Length; i++)
        {
            var c = s[i];
            if (c == '(') depth++;
            else if (c == ')') depth--;
            else if (depth == 0 && s.AsSpan(i, op.Length).SequenceEqual(op))
            {
                parts.Add(s[start..i].Trim());
                i += op.Length - 1;
                start = i + 1;
            }
        }
        parts.Add(s[start..].Trim());
        return parts;
    }

    private static string StripOuterParens(string s)
    {
        while (s.StartsWith('(') && s.EndsWith(')') && WrapsWhole(s))
            s = s[1..^1].Trim();
        return s;
    }

    private static bool WrapsWhole(string s)
    {
        var depth = 0;
        for (var i = 0; i < s.Length - 1; i++)
        {
            if (s[i] == '(') depth++;
            else if (s[i] == ')') depth--;
            if (depth == 0) return false;
        }
        return true;
    }

    private static bool HasTopLevelLogical(string s)
    {
        var depth = 0;
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (c == '(') depth++;
            else if (c == ')') depth--;
            else if (depth == 0)
            {
                if (c == '?') return true;
                if (i + 1 < s.Length && ((c == '&' && s[i + 1] == '&') || (c == '|' && s[i + 1] == '|')))
                    return true;
            }
        }
        return false;
    }

    private static bool HasTopLevelTernary(string s)
    {
        var depth = 0;
        foreach (var c in s)
        {
            if (c == '(') depth++;
            else if (c == ')') depth--;
            else if (depth == 0 && c == '?') return true;
        }
        return false;
    }

    private static bool IsSimpleAtom(string s) =>
        s.Length > 0 && !s.Any(c => c is ' ' or '&' or '|' or '=' or '<' or '>' or '?');
}