using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.Core.Fields;

namespace Parallax.Tests.Fields;

public sealed class FieldExportTests
{
    private const string Id = "demo.inlet";
    private static FieldLibrary Create(Sandbox box, bool reverse = false)
    {
        string from = Sandbox.Input("content");
        var files = Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal);
        foreach (var file in reverse ? files.Reverse() : files)
            OutputFiles.WriteNew(box.At(Path.Combine("data", Path.GetRelativePath(from, file))), File.ReadAllBytes(file));
        return new(box.At("data"), box.At("user"));
    }

    private static string Pack(FieldLibrary library, string id = Id) => Path.Combine(library.Mods, id);
    private static string Selection(FieldLibrary library, string id = Id) => Path.Combine(library.Profiles, id + ".json");
    private static FieldContent Reload(FieldLibrary library) =>
        library.Installed.ResolveField(PackResolver.LoadProfile(Selection(library)));

    private static string[] Hashes(string folder) =>
        [.. Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            .Select(path => Path.GetRelativePath(folder, path) + ":" + JsonData.Digest(File.ReadAllBytes(path)))];

    private static List<string> Play(FieldSession session)
    {
        List<string> states = [JsonData.Digest(JsonData.Write(session.State))];
        session.Committed += f => states.Add(JsonData.Digest(JsonData.Write(f.State)));
        session.Finish();
        return states;
    }

    [Fact]
    public void PublishedEditsPreserveTheSourceAndEveryTickEvenAfterRemovingTheInstallation()
    {
        using var archive = new Sandbox();
        List<string> original;
        using (var box = new Sandbox())
        {
            var library = Create(box);
            var before = Hashes(library.DataRoot);
            var content = library.BuiltIn("integrated");
            var s = content.Draft;
            var draft = s with
            {
                Teams = s.Teams.SetItem(0, s.Teams[0] with { Color = "#876543" }),
                Roster = s.Roster.SetItem(0, s.Roster[0] with { DelayTicks = 17, Fixed = true }),
                ScoreRule = s.ScoreRule with { BonusPoints = 5 },
                Environment = new(9, "rain")
            };
            var saved = FieldExporter.Publish(library, content, draft, Id, "入江",
                new Dictionary<string, string> { ["rover"] = "調査車一号" });
            Assert.NotEqual(s.ScenarioId, saved.Draft.ScenarioId);
            Assert.Equal(Id + ":" + saved.Draft.ScenarioId, saved.Lock.Scenario);
            Assert.Equal(content.Lock.Packs, saved.Lock.Packs.SkipLast(1));
            Assert.Equal(Id, saved.Lock.Packs[^1].Id);
            Assert.Equal("1.0.0", saved.Lock.Packs[^1].Version);
            Assert.Equal("#876543", saved.Palette.TeamA);
            var manifest = JsonData.Read<Manifest>(File.ReadAllBytes(Path.Combine(Pack(library), "manifest.json")));
            Assert.Equal(content.Lock.Packs.Select(p => new PackRef(p.Id, p.Version)), manifest.Requires);
            Assert.All(saved.Draft.UnitCatalog, t => Assert.StartsWith(Id + ":", t.NameKey));
            var loaded = Reload(library);
            Assert.Equal(JsonData.Write(saved.Lock), JsonData.Write(loaded.Lock));
            Assert.Equal(JsonData.Write(saved.Draft), JsonData.Write(loaded.Draft));
            Assert.Equal("調査車一号", loaded.NameOf(loaded.Draft.UnitCatalog.Single(t => t.Id == "rover"), "ja-JP"));
            Assert.Equal("調査艇", loaded.NameOf(loaded.Draft.UnitCatalog.Single(t => t.Id == "skimmer")));
            Assert.Equal(before, Hashes(library.DataRoot));
            Assert.Equal(JsonData.Write(s), JsonData.Write(library.BuiltIn("integrated").Draft));
            var baseline = new FieldSession(content.Edit(draft));
            original = Play(baseline);
            var game = new FieldSession(loaded);
            var recording = new FieldRecording(archive.At("match"), game);
            Assert.Equal(original, Play(game));
            Assert.Equal(baseline.Result, game.Result);
            Assert.Equal(baseline.Events, game.Events);
            recording.Commit();
            Assert.Equal(before, Hashes(library.DataRoot));
        }
        var verified = FieldRecording.Verify(archive.At("match"));
        Assert.Equal(original[^1], JsonData.Digest(JsonData.Write(verified.State)));
        Assert.Equal("調査車一号", verified.Content.NameOf(verified.Scenario.UnitCatalog.Single(t => t.Id == "rover")));
    }

    [Fact]
    public void TwoExportsHaveDistinctIdentitiesAndPreserveTheirTranslationsAndOrder()
    {
        using var box = new Sandbox();
        using var other = new Sandbox();
        var library = Create(box);
        var source = library.BuiltIn("ground");
        var s = source.Draft;
        var draft = s with { UnitCatalog = s.UnitCatalog.Add(s.UnitCatalog[0] with { Id = "Rover" }) };
        var first = FieldExporter.Publish(library, source, draft, Id, "一",
            new Dictionary<string, string> { ["rover"] = "小型", ["Rover"] = "大型" });
        var hashes = Hashes(Pack(library));
        var copy = FieldExporter.Publish(library, first, first.Draft, "test.second", "二");
        Assert.NotEqual(first.Draft.ScenarioId, copy.Draft.ScenarioId);
        Assert.Equal("小型", copy.NameOf(copy.Draft.UnitCatalog.Single(t => t.Id == "rover")));
        Assert.Equal("大型", copy.NameOf(copy.Draft.UnitCatalog.Single(t => t.Id == "Rover")));
        Assert.Equal(hashes, Hashes(Pack(library)));
        var reverse = Create(other, reverse: true);
        Sandbox.Copy(Pack(library, "test.second"), Pack(reverse, "test.second"));
        Sandbox.Copy(Pack(library), Pack(reverse));
        var profile = PackResolver.LoadProfile(Selection(library, "test.second"));
        var loaded = reverse.Installed.ResolveField(profile);
        Assert.Equal(JsonData.Write(copy.Lock), JsonData.Write(loaded.Lock));
        Assert.Equal(JsonData.Write(copy.Draft), JsonData.Write(loaded.Draft));
        Assert.Equal("大型", loaded.NameOf(loaded.Draft.UnitCatalog[^1]));
    }

    [Theory]
    [InlineData("pf.base", "RESERVED")]
    [InlineData("pf.survey", "RESERVED")]
    [InlineData("bad", "ID")]
    [InlineData("bad.Name", "ID")]
    [InlineData("../bad.name", "ID")]
    [InlineData("con.name", "PATH")]
    public void RejectsInvalidAndReservedPackIds(string id, string code)
    {
        using var box = new Sandbox();
        var library = Create(box);
        var source = library.BuiltIn("ground");
        Assert.Equal(code, Assert.Throws<ValidationError>(() =>
            FieldExporter.Publish(library, source, source.Draft, id, "例")).Code);
        Assert.False(Directory.Exists(library.UserRoot));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NeverOverwritesAnExistingPackOrProfile(bool pack)
    {
        using var box = new Sandbox();
        var library = Create(box);
        var source = library.BuiltIn("sea");
        OutputFiles.WriteNew(pack ? Path.Combine(Pack(library), "keep.json") : Selection(library), [1, 2]);
        string[] before = Hashes(library.UserRoot);
        Assert.Throws<IOException>(() => FieldExporter.Publish(library, source, source.Draft, Id, "新規"));
        Assert.Equal(before, Hashes(library.UserRoot));
        Assert.Equal(pack, Directory.Exists(Pack(library)));
        Assert.Equal(!pack, File.Exists(Selection(library)));
    }

    [Fact]
    public void SourceChangedAtSameVersionCancelsBothOutputs()
    {
        using var box = new Sandbox();
        var library = Create(box);
        var source = library.BuiltIn("sea");
        File.AppendAllText(box.At("data/mods/pf.survey/units/diver.json"), " ");
        var hashes = Hashes(library.DataRoot);
        Assert.Equal("CHANGED", Assert.Throws<ValidationError>(() =>
            FieldExporter.Publish(library, source, source.Draft, Id, "新規")).Code);
        Assert.Equal(hashes, Hashes(library.DataRoot));
        Assert.False(Directory.Exists(Pack(library)));
        Assert.False(File.Exists(Selection(library)));
        Assert.Empty(Directory.EnumerateFileSystemEntries(library.UserRoot, ".publication-*"));
    }

    [Fact]
    public void DraftModeRelaxesOnlyTheSavedGridAndNeverSourceValidation()
    {
        using var box = new Sandbox();
        var library = Create(box);
        var profile = PackResolver.LoadProfile(box.At("data/profiles/integrated.json"));
        var draft = FieldGenerator.Empty(24, 16);
        var loaded = library.Installed.ResolveField(profile, draft, unfinished: true);
        Assert.Same(draft, loaded.Draft);
        Assert.Throws<ValidationError>(() => library.Installed.ResolveField(profile, draft));
        Assert.Throws<ValidationError>(() => new FieldSession(loaded));
        Assert.Throws<ValidationError>(() => FieldExporter.Publish(library, loaded, draft, Id, "未完成"));
        var invalid = draft with { Environment = new(24, "clear") };
        Assert.Throws<ValidationError>(() => library.Installed.ResolveField(profile, invalid, unfinished: true));
        string path = box.At("data/mods/pf.survey/scenarios/integrated.json");
        File.WriteAllText(path, File.ReadAllText(path).Replace("pf.survey:rover", "pf.survey:unknown"));
        Assert.Equal("REFERENCE", Assert.Throws<ValidationError>(() =>
            library.Installed.ResolveField(profile, draft, unfinished: true)).Code);
    }

    private static FieldLibrary Localized(Sandbox box)
    {
        var library = Create(box);
        var source = library.BuiltIn("integrated");
        FieldExporter.Publish(library, source, source.Draft, Id, "入江");
        return library;
    }

    private static void AddLocale(FieldLibrary library, string language)
    {
        string folder = Pack(library);
        string path = Path.Combine(folder, "manifest.json");
        var manifest = JsonData.Read<Manifest>(File.ReadAllBytes(path));
        var entry = new Entry("locale", "second", "locales/second.json");
        File.WriteAllBytes(path, JsonData.Write(manifest with { Content = manifest.Content.Add(entry) }));
        var strings = new Dictionary<string, string> { [Id + ":rover"] = "[b]A {0}[/b]" };
        OutputFiles.WriteNew(Path.Combine(folder, entry.File), JsonData.Write(new { language, strings }));
    }

    [Fact]
    public void LanguageFallbackIsLocalAndDisplaysLiteralTextWithoutInterpretingIt()
    {
        using var box = new Sandbox();
        var library = Localized(box);
        var before = Reload(library);
        AddLocale(library, "en");
        var content = Reload(library);
        var rover = content.Draft.UnitCatalog.Single(t => t.Id == "rover");
        Assert.Equal("[b]A {0}[/b]", content.NameOf(rover, "en-US"));
        Assert.Equal("調査車", content.NameOf(rover));
        Assert.Equal("rover", content.NameOf(rover, "de"));
        Assert.Equal("rover", before.NameOf(rover, "en-US"));
        Assert.NotEqual(before.Lock.Packs[^1].Sha256, content.Lock.Packs[^1].Sha256);
        Assert.Equal("UNSUPPORTED_KIND", Assert.Throws<ValidationError>(() =>
            library.Installed.Resolve(PackResolver.LoadProfile(Selection(library)))).Code);
    }

    [Fact]
    public void RejectsDuplicateTranslationsAcrossFilesOfSameLanguage()
    {
        using var box = new Sandbox();
        var library = Localized(box);
        AddLocale(library, "ja");
        Assert.Equal("DUP_ID", Assert.Throws<ValidationError>(() => Reload(library)).Code);
    }

    [Theory]
    [InlineData("{\"language\":\"ja_JP\",\"strings\":{\"demo.inlet:rover\":\"車\"}}", "BAD_SHAPE")]
    [InlineData("{\"language\":\"ja\",\"strings\":{\"pf.survey:rover\":\"車\"}}", "REFERENCE")]
    [InlineData("{\"language\":\"ja\",\"strings\":{\"demo.inlet2:rover\":\"車\"}}", "REFERENCE")]
    [InlineData("{\"language\":\"ja\",\"strings\":{\"demo.inlet:rover\":\" \\t\"}}", "BAD_SHAPE")]
    [InlineData("{\"language\":\"ja\",\"strings\":{\"demo.inlet:rover\":null}}", "BAD_SHAPE")]
    [InlineData("{\"language\":\"ja\",\"strings\":{\"demo.inlet:rover\":\"a\",\"demo.inlet:rover\":\"b\"}}", "BAD_SHAPE")]
    [InlineData("{\"language\":\"ja\",\"strings\":{}}", "SIZE")]
    [InlineData("{\"language\":\"ja\",\"strings\":{\"demo.inlet:rover\":\"a\"},\"extra\":0}", "BAD_SHAPE")]
    public void InvalidLocalesAreRejectedBeforeReplacingTheCatalog(string data, string code)
    {
        using var box = new Sandbox();
        var library = Localized(box);
        var previous = Reload(library);
        File.WriteAllText(Path.Combine(Pack(library), "locales/ja.json"), data);
        var error = Assert.Throws<ValidationError>(() => Reload(library));
        Assert.Equal(code, error.Code);
        Assert.Equal(Id, error.PackId);
        Assert.Equal("locales/ja.json", error.File);
        Assert.Equal("調査車", previous.NameOf(previous.Draft.UnitCatalog.Single(t => t.Id == "rover")));
    }

    [Fact]
    public void EnforcesPerFileAndDisplayLengthBounds()
    {
        using var box = new Sandbox();
        var library = Localized(box);
        var strings = Enumerable.Range(0, 256).ToDictionary(i => Id + ":label-" + i, i => new string('字', 96));
        void Save() => File.WriteAllBytes(Path.Combine(Pack(library), "locales/ja.json"),
            JsonData.Write(new { language = "ja", strings }));
        Save();
        Assert.Equal(256, Reload(library).Locales["ja"].Count);
        strings.Add(Id + ":more", "追加");
        Save();
        Assert.Equal("SIZE", Assert.Throws<ValidationError>(() => Reload(library)).Code);
        strings.Remove(Id + ":more");
        strings[Id + ":label-1"] += "字";
        Save();
        Assert.Equal("BAD_SHAPE", Assert.Throws<ValidationError>(() => Reload(library)).Code);
    }

    [Fact]
    public void RefusesToPublishThroughALinkedRoot()
    {
        if (OperatingSystem.IsWindows()) return;
        using var box = new Sandbox();
        var library = Create(box);
        var source = library.BuiltIn("integrated");
        Directory.CreateDirectory(library.UserRoot);
        var destination = Directory.CreateDirectory(box.At("outside"));
        Directory.CreateSymbolicLink(library.Profiles, destination.FullName);
        Assert.Equal("PATH", Assert.Throws<ValidationError>(() =>
            FieldExporter.Publish(library, source, source.Draft, Id, "例")).Code);
        Assert.Empty(destination.EnumerateFileSystemInfos());
        Assert.False(Directory.Exists(Pack(library)));
    }
}
