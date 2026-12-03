using System.Collections.ObjectModel;
using System.Globalization;
using CharacterPlayer.Wpf.ViewModels;
using CharacterRuntime.Pack;
using CharacterRuntime.Script;
using CharacterRuntime.Script.Syntax;

namespace CharacterPlayer.Wpf.Models;

/// <summary>A CharacterScript diagnostic of the snapshot that produced it (<see cref="Text"/>): selecting it selects its span only while the
/// editor still holds that text.</summary>
public sealed record ScriptDiagnosticRow(string Severity, string Code, string Message, int Line, int Column, SourceSpan Span, string Text)
{
    public string Location => Line > 0 ? $"{Line}:{Column}" : "";
    public static ScriptDiagnosticRow From(ScriptDiagnostic d, string text)
        => new(d.IsError ? "error" : "warning", d.Code, d.Message, d.Span.StartLine, d.Span.StartColumn, d.Span, text);
    /// <summary>A refusal without a source position (requirements, entry, run-time refusal codes).</summary>
    public static ScriptDiagnosticRow Refusal(string code, string message, string text) => new("error", code, message, 0, 0, default, text);
}

/// <summary>One script event (CharacterScript.md §16.4) of the Script tab's list; <c>script-statement</c> is not listed.</summary>
public sealed record ScriptEventRow(double TimeMs, string Type, string Line, string Detail)
{
    public string Time => TimeMs.ToString("0", CultureInfo.InvariantCulture);

    public static ScriptEventRow From(ScriptEvent e, Func<int?, int?> line)
    {
        static string Args(IReadOnlyList<ScriptValue>? a) => a is { Count: > 0 } ? "(" + string.Join(", ", a.Select(v => v.ToString())) + ")" : "";
        static string Error(ScriptExecutionError x) => $"error {x.Number}: {x.Description}" + (x.Source.Length > 0 ? $" ({x.Source})" : "");
        string detail = e.Type switch
        {
            "script-started" => $"#{e.Execution?.Id} {e.Entry}{Args(e.Arguments)}",
            "script-submitted" => $"#{e.Execution?.Id} {e.Agent?.Name}: request #{e.Request?.Id} {e.Request?.Kind} {e.Request?.Name}",
            "script-request-ended" => $"{e.Agent?.Name}: request #{e.Request?.Id} {e.Status}{(e.Code != null ? " " + e.Code : "")}",
            "script-host-call" => $"call {e.Call}: {e.Object}.{e.Member}",
            "script-host-result" => $"call {e.Call}" + (e.ErrorNumber is int n ? $" error {n}" : e.Result is { } r ? " = " + r : ""),
            "script-raised" => $"{e.Event}{Args(e.Arguments)}",
            "script-event-queued" or "script-event-dropped" or "script-event-taken" or "script-event-removed"
                => $"{e.Source?.Agent?.Name ?? e.Source?.Binding}.{e.Event}{Args(e.Arguments)}{(e.By != null ? " by " + e.By : "")}",
            "script-error" => (e.Error is { } x ? Error(x) : "") + (e.Handled == true ? " (handled)" : ""),
            "script-paused" => $"#{e.Execution?.Id} {e.Reason}",
            "script-ended" => $"#{e.Execution?.Id} {e.Execution?.Entry} {e.Status}" + (e.Error is { } y ? " — " + Error(y) : ""),
            _ => "",
        };
        return new(e.TimeMs, e.Type, line(e.Statement ?? e.Error?.Statement)?.ToString(CultureInfo.InvariantCulture) ?? "", detail);
    }
}

/// <summary>What the host supplies for one name the script uses: a <c>LoadCharacter</c> id (standalone scripts: the character whose source
/// the script loads as its own Script character), a <c>HostCharacter</c> name (a loaded Host character), or information only (resources,
/// package characters, host objects).</summary>
public sealed class BindingRow : ObservableObject
{
    CharacterViewModel? selected;
    readonly Action changed;

    public BindingRow(string kind, string name, string note, bool bindable, Action changed)
    { Kind = kind; Name = name; Note = note; IsBindable = bindable; this.changed = changed; }
    public string Kind { get; }
    public string Name { get; }
    /// <summary>Why the row cannot be bound (resources, package characters, host objects), or empty.</summary>
    public string Note { get; }
    public bool IsBindable { get; }
    public ObservableCollection<CharacterViewModel> Choices { get; } = [];
    public CharacterViewModel? Selected { get => selected; set { if (Set(ref selected, value)) changed(); } }
    /// <summary>Selects without notifying the workspace (initial selection and choice refreshes).</summary>
    internal void Preset(CharacterViewModel? value) { selected = value; Raise(nameof(Selected)); }
}

/// <summary>A diagnostic of the open package: from opening (<c>open</c>), validation (<c>validation</c>) or one entry (<c>entry</c>).</summary>
public sealed record PackageDiagnosticRow(string From, string Severity, string Code, string Path, string Message, string Location)
{
    public static PackageDiagnosticRow Of(string from, PackDiagnostic d)
        => new(from, d.IsError ? "error" : "warning", d.Code, d.Path, d.Message + (d.Detail != null ? $" ({d.Detail})" : ""), d.Line > 0 ? $"{d.Line}:{d.Column}" : "");
}

/// <summary>A character entry of the open package.</summary>
public sealed record PackageCharacterRow(string Id, string Name, string Languages);
/// <summary>A script variant of the open package.</summary>
public sealed record PackageScriptRow(string Id, string Title, string Language, string Entries, string Requirements, PackScriptEntry Entry);
/// <summary>A resource variant of the open package.</summary>
public sealed record PackageResourceRow(string Id, string Type, string Language, string Size);
