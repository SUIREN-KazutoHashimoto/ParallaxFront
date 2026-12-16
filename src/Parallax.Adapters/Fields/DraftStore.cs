using Parallax.App;
using Parallax.App.Fields;
using Parallax.Core.Fields;

namespace Parallax.Adapters.Fields;

public sealed record DraftDocument(int DraftVersion, string Name, ContentLock Origin, FieldScenario Scenario);

/// <summary>Private drafts contain the edited arrays plus exact content provenance. Only new files are written.</summary>
public sealed class DraftStore(FieldLibrary library)
{
    public string SaveAs(string name, FieldContent origin, FieldScenario draft)
    {
        FieldValidator.ValidateShape(draft);
        RequireName(name);
        string id = "draft-" + Guid.NewGuid().ToString("N");
        string path = BoundedFiles.Inside(library.Drafts, name + ".json");
        var copy = new DraftDocument(1, name, origin.Lock, draft with { ScenarioId = id });
        byte[] bytes = JsonData.Write(copy);
        if (bytes.Length > BoundedFiles.DataLimit) throw new ValidationError("SIZE", "Draft is too large.");
        OutputFiles.RequireUnused(path);
        Directory.CreateDirectory(library.Drafts);
        BoundedFiles.NoLinks(library.Drafts);
        var temporary = path + ".partial-" + Guid.NewGuid().ToString("N");
        OutputFiles.WriteNew(temporary, bytes);
        try { File.Move(temporary, path); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        return path;
    }

    public FieldContent Read(string path)
    {
        var document = JsonData.Read<DraftDocument>(BoundedFiles.Read(path, BoundedFiles.DataLimit));
        if (document.DraftVersion != 1 || document.Origin.LockVersion != 1)
            throw new ValidationError("VERSION", "Unsupported draft or content lock.");
        RequireName(document.Name);
        FieldValidator.ValidateShape(document.Scenario);
        var source = document.Origin;
        if (source.Packs.Length is < 1 or > BoundedFiles.MaxPacks || source.Packs.Any(p => p == null))
            throw new ValidationError("BAD_SHAPE", "Invalid draft dependencies.");
        var profile = new Profile(1, [.. source.Packs.Select(p => new PackRef(p.Id, p.Version))],
            source.Scenario, source.Palette);
        var content = library.Installed.ResolveField(profile, document.Scenario, unfinished: true);
        if (!JsonData.Write(source).AsSpan().SequenceEqual(JsonData.Write(content.Lock)))
            throw new ValidationError("CONTENT_CHANGED", "The original pack version or its data has changed.");
        return content;
    }

    public IEnumerable<string> Names()
    {
        if (!Directory.Exists(library.Drafts)) return [];
        BoundedFiles.NoLinks(library.Drafts);
        return Directory.EnumerateFiles(library.Drafts, "*.json")
            .OrderByDescending(File.GetLastWriteTimeUtc).ThenBy(Path.GetFileName, StringComparer.Ordinal);
    }

    private static void RequireName(string name)
    {
        if (name.Length is < 1 or > 48 || name != name.Trim() || name.Any(c =>
            !char.IsLetterOrDigit(c) && c is not ('-' or '_' or ' ')))
            throw new ValidationError("INPUT", "下書き名には48文字以内の英数字・日本語・空白・ハイフン・下線を指定してください");
    }
}
