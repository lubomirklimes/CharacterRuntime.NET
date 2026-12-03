using System.Diagnostics;
using System.Text;
using CharacterRuntime.Script.Execution;
using Xunit;
using Xunit.Abstractions;

namespace CharacterRuntime.Script.Tests.Execution;

/// <summary>
/// The interpreter's native stack use must not depend on the script (CharacterScript.md §9.8): the worst legal script — 64 frames, each
/// with blocks nested to the limit, a deep expression around the recursive call, string operations, ByRef arguments, <c>With</c> and
/// <c>Parallel</c> — runs to the same result on a 512 KiB thread as anywhere else, and error 28 comes only from the frame limit.
/// </summary>
public sealed class NativeStackTests(ITestOutputHelper output)
{
    const int StackSize = 512 * 1024;

    /// <summary>Runs the script-eval runner on a thread with a 512 KiB stack.</summary>
    static ScriptEvalResult OnSmallStack(string source, ScriptLimits? limits = null)
    {
        ScriptEvalResult? result = null;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { result = ScriptEvalRunner.Run(source, limits: limits); }
            catch (Exception e) { failure = e; }
        }, StackSize);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new Xunit.Sdk.XunitException("The run threw: " + failure);
        return result!;
    }

    /// <summary>
    /// <c>Function F(n, acc)</c>: <paramref name="blocks"/> nested blocks (If, For, Do, While, With, Select alternating; optionally a
    /// Parallel whose first branch holds them), and at the innermost level an expression of nesting depth <paramref name="depth"/>
    /// around the recursive call <c>F(n - 1, acc)</c>; the bottom frame sleeps, so the whole chain suspends and resumes.
    /// </summary>
    static string Worst(int blocks, int depth, bool parallel)
    {
        var sb = new StringBuilder("Version 1.0\nEvent Out(ByVal S As String)\nType Cell\n    V As Long\nEnd Type\nDim Box As Cell\nDim Cells(1 To 4) As Cell\n");
        sb.Append("Function F(ByVal n As Long, acc As String) As Long\n");
        for (int v = 0; v < 32; v++) sb.Append($"    Dim v{v} As Long\n");
        sb.Append("    If n = 0 Then\n        Sleep 1\n        acc = acc & \"!\"\n        F = 0\n        Exit Function\n    End If\n");
        var closers = new Stack<string>();
        int open = 0;
        if (parallel)
        {
            sb.Append("    Parallel\n    Branch\n");
            closers.Push("    Branch\n        Sleep 1\n    End Parallel\n");
            open += 2;
        }
        string[] kinds = ["If", "For", "Do", "While", "With", "Select"];
        for (int b = 0; open < blocks; b++, open++)
        {
            switch (kinds[b % kinds.Length])
            {
                case "If": sb.Append("If n > 0 Then\n"); closers.Push("End If\n"); break;
                case "For": sb.Append($"For v{b} = 1 To 1\n"); closers.Push("Next\n"); break;
                case "Do": sb.Append($"Do While v{b} = 0\nv{b} = 1\n"); closers.Push("Loop\n"); break;
                case "While": sb.Append($"While v{b} = 0\nv{b} = 1\n"); closers.Push("Wend\n"); break;
                case "With": sb.Append("With Cells(2)\n.V = .V + 1\n"); closers.Push("End With\n"); break;
                default: sb.Append("Select Case n Mod 2\nCase 0, 1\n"); closers.Push("End Select\n"); break;
            }
        }
        string expr = "F(n - 1, acc)";
        // each "(1 + x)" adds a parenthesized and a binary level
        for (int d = 2; d + 2 <= depth; d += 2) expr = "(1 + " + expr + ")";
        sb.Append("acc = acc & Left$(\"xy\", 1)\n");
        sb.Append("F = Len(acc) * 0 + " + expr + "\n");
        while (closers.Count > 0) sb.Append(closers.Pop());
        sb.Append("End Function\n");
        sb.Append("Public Sub Main()\n    Dim s As String\n    Dim r As Long\n    r = F(63 - 1, s)\n    RaiseEvent Out(CStr(r) & \" \" & CStr(Len(s)))\nEnd Sub\n");
        return sb.ToString();
    }

    /// <summary>The deepest nesting and expression depth that the parser and binder accept (the static limits of §17).</summary>
    static string WorstAccepted(bool parallel)
    {
        for (int blocks = 31; blocks > 0; blocks--)
        {
            for (int depth = 32; depth > 2; depth -= 2)
            {
                string source = Worst(blocks, depth, parallel);
                var parsed = CharacterScript.Parse(source);
                if (!parsed.Success) continue;
                if (CharacterScript.Validate(parsed.Tree!).Any(d => d.IsError)) continue;
                return source;
            }
        }
        throw new InvalidOperationException("No variant is accepted.");
    }

    static int Expected(string source)
    {
        // every frame adds (depth/2 - 1) ones; F(0) = 0
        int ones = source.Split('\n').Single(l => l.StartsWith("F = Len(acc)", StringComparison.Ordinal)).Split("(1 + ").Length - 1;
        return 62 * ones;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WorstLegalRecursion_CompletesOn512KiBStack(bool parallel)
    {
        string source = WorstAccepted(parallel);
        var r = OnSmallStack(source);
        Assert.True(r.Status == "completed", $"{r.Status} {r.Error} {string.Join(";", r.Errors)}");
        // 62 recursive frames each append "x", the bottom appends "!"
        Assert.Equal([$"{Expected(source)} 63"], r.Raised.Select(x => TestHost.Text(x.Arguments[0])));
        Assert.Empty(r.Errors);
    }

    [Fact]
    public void FrameLimit_StillError28_OnSmallStack()
    {
        string source = Worst(8, 16, parallel: false).Replace("r = F(63 - 1, s)", "r = F(63, s)");
        var r = OnSmallStack(source);
        Assert.Equal("failed", r.Status);
        Assert.Equal(28, r.Error!.Value.Number);
    }

    [Fact]
    public void RaisedCallDepthLimit_UsesHeapNotNativeStack()
    {
        // a host may raise the call depth to 128 frames (twice the default)
        string source = Worst(12, 20, parallel: false).Replace("r = F(63 - 1, s)", "r = F(126, s)");
        var r = OnSmallStack(source, new ScriptLimits { MaxCallDepth = 128 });
        Assert.True(r.Status == "completed", $"{r.Status} {r.Error}");
    }

    [Fact]
    public void Throughput_StatementsPerSecond()
    {
        const string source = """
            Version 1.0
            Function Twice(ByVal x As Long) As Long
                Twice = x * 2
            End Function
            Public Sub Main()
                Dim i As Long, s As Double, k As Long
                For i = 1 To 200000
                    s = s + Sqr(i) * 0.5
                    k = (k + Twice(i)) Mod 1000
                    If i Mod 10000 = 0 Then Sleep 1
                Next i
            End Sub
            """;
        ScriptEvalRunner.Run(source);   // warm-up
        var watch = Stopwatch.StartNew();
        var r = ScriptEvalRunner.Run(source);
        double seconds = watch.Elapsed.TotalSeconds;
        Assert.Equal("completed", r.Status);
        // per iteration: For, 2 assignments, If, and the function's assignment
        output.WriteLine($"{200000 * 5 / seconds / 1e6:F2} M statements/s");
    }
}
