using CharacterRuntime.Script.Tests.Syntax;
using Xunit;
using static CharacterRuntime.Script.Tests.Binding.BindingTestSupport;

namespace CharacterRuntime.Script.Tests.Binding;

/// <summary>The approved examples bind without diagnostics in a suitable environment, and without errors when nothing is resolved.</summary>
public sealed class ExampleBindingTests
{
    public static IEnumerable<object[]> Examples() => SyntaxTestSupport.ExampleNames();

    [Theory, MemberData(nameof(Examples))]
    public void ValidatesWithoutDiagnosticsInItsEnvironment(string name)
    {
        var tree = CharacterScript.Parse(SyntaxTestSupport.Example(name)).Tree!;
        var diagnostics = CharacterScript.Validate(tree, ExampleEnvironment);
        Assert.True(diagnostics.Count == 0, string.Join("\n", diagnostics));
        var program = CharacterScript.Bind(tree, ExampleEnvironment, out _);
        Assert.True(program.IsExecutable);
    }

    [Theory, MemberData(nameof(Examples))]
    public void ValidatesWithoutErrorsWithoutEnvironment(string name)
    {
        var tree = CharacterScript.Parse(SyntaxTestSupport.Example(name)).Tree!;
        var diagnostics = CharacterScript.Validate(tree);
        Assert.True(diagnostics.All(d => !d.IsError), string.Join("\n", diagnostics));
        Assert.All(diagnostics, d => Assert.Equal("unchecked-member", d.Code));
    }
}
