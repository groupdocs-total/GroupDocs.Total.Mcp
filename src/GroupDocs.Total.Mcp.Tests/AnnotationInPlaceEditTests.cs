using System.Text.Json;
using GroupDocs.Annotation;
using GroupDocs.Annotation.Models;
using GroupDocs.Annotation.Models.AnnotationModels;
using GroupDocs.Mcp.Core;
using GroupDocs.Mcp.Core.Licensing;
using GroupDocs.Mcp.Local.Storage;
using GroupDocs.Total.Mcp.Tools.Annotation;
using Moq;
using Xunit;

namespace GroupDocs.Total.Mcp.Tests;

/// <summary>
/// Covers the five annotation tools that save a document over the file it was read from.
/// </summary>
/// <remarks>
/// Unlike the tests per tool, these use the real storage and the real engine. The tools failed on every file in
/// storage, because the file was still open when it was written, and a mocked storage cannot show that.
/// </remarks>
public sealed class AnnotationInPlaceEditTests : IDisposable
{
    private const string OutputPathVariable = "GROUPDOCS_MCP_OUTPUT_PATH";

    private static readonly string SamplePdfPath =
        Path.Combine(AppContext.BaseDirectory, "TestData", "sample.pdf");

    private static readonly string SampleDocxPath =
        Path.Combine(AppContext.BaseDirectory, "TestData", "sample.docx");

    private readonly string? _outputPathBefore = Environment.GetEnvironmentVariable(OutputPathVariable);
    private readonly string _folder = Directory.CreateTempSubdirectory("gd_mcp_test_").FullName;
    private readonly ILicenseManager _license = Mock.Of<ILicenseManager>();
    private IFileStorage _storage = null!;
    private IFileResolver _resolver = null!;
    private OutputHelper _output = null!;

    public AnnotationInPlaceEditTests() => GivenOutputFolder(null);

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(OutputPathVariable, _outputPathBefore);
        Directory.Delete(_folder, recursive: true);
    }

    // ---- editing a file in storage -------------------------------------------------------------------

    /// <param name="outputFolder">Not set, or the storage folder itself, as in the install configurations.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Edits_ChangeTheFileInStorage(string? outputFolder)
    {
        GivenOutputFolder(outputFolder);
        GivenAnnotatedPdf("a.pdf", "first", "second");
        var id = (await List("a.pdf"))[0].Id;

        ThenSaved(await Update("a.pdf", id, message: "changed", x: 50, width: 300));
        ThenSaved(await AddReply("a.pdf", id, "fixed"));

        var note = (await List("a.pdf"))[0];
        Assert.Equal("changed", note.Message);
        Assert.Equal((50, 300), (note.Box!.X, note.Box.Width));
        Assert.Equal("fixed", Assert.Single(note.Replies).Comment);

        ThenSaved(await RemoveReplies("a.pdf"));
        Assert.Empty((await List("a.pdf"))[0].Replies);

        ThenSaved(await RemoveAnnotations("a.pdf", ids: $"{id}"));
        Assert.Equal("second", Assert.Single(await List("a.pdf")).Message);
        Assert.Equal(["a.pdf"], Files());
    }

    /// <summary>Agents answer "reply to every comment" with several calls at once.</summary>
    [Fact]
    public async Task Edits_SentAtTheSameTime_AllArrive()
    {
        GivenAnnotatedPdf("a.pdf", "first");
        var id = (await List("a.pdf"))[0].Id;

        var results = await Task.WhenAll(
            Enumerable.Range(1, 5).Select(i => Task.Run(() => AddReply("a.pdf", id, $"reply {i}"))));

        Assert.All(results, ThenSaved);
        Assert.Equal(5, (await List("a.pdf"))[0].Replies.Select(r => r.Id).Distinct().Count());
    }

    /// <summary>A highlight has points instead of a box. The answer used to claim that it had been moved.</summary>
    /// <remarks>With a Word document, because the engine does not highlight PDF files without a license.</remarks>
    [Fact]
    public async Task Highlight_CannotBeMoved()
    {
        Annotate(SampleDocxPath, "a.docx", annotator => annotator.Add(new HighlightAnnotation
        {
            Message = "first", Points = [new(100, 100), new(300, 100), new(100, 150), new(300, 150)]
        }));
        var id = (await List("a.docx"))[0].Id;
        var before = Read("a.docx");

        Assert.Contains("cannot be moved or resized", await Update("a.docx", id, message: "moved", x: 50));
        Assert.Equal(before, Read("a.docx"));

        ThenSaved(await Update("a.docx", id, message: "changed"));
        Assert.Equal("changed", (await List("a.docx"))[0].Message);
    }

    // ---- replies -------------------------------------------------------------------------------------

    /// <summary>The engine leaves the id of a new reply at 0. Removing one reply by id then removed all of them.</summary>
    [Fact]
    public async Task AddReply_GivesEveryReplyItsOwnId()
    {
        GivenAnnotatedPdf("a.pdf", "first", "second");
        var ids = (await List("a.pdf")).Select(a => a.Id).ToArray();

        await AddReply("a.pdf", ids[0], "one");
        await AddReply("a.pdf", ids[0], "two");
        await AddReply("a.pdf", ids[1], "three");
        var two = (await Replies("a.pdf")).Single(r => r.Comment == "two").Id;

        ThenSaved(await RemoveReplies("a.pdf", replyIds: $"{two}"));
        Assert.Equal(["one", "three"], (await Replies("a.pdf")).Select(r => r.Comment));
    }

    [Fact]
    public async Task RemoveReplies_WhenRepliesShareAnId_RemovesNothing()
    {
        GivenAnnotatedPdf("a.pdf", "first");
        Annotate(PathOf("a.pdf"), "a.pdf", annotator =>
        {
            var annotations = annotator.Get();
            annotations[0].Replies = [new Reply { Comment = "one" }, new Reply { Comment = "two" }];
            annotator.Update(annotations);
        });

        Assert.Contains("belongs to 2 replies", await RemoveReplies("a.pdf", replyIds: "0"));

        Assert.Equal(["one", "two"], (await Replies("a.pdf")).Select(r => r.Comment));
    }

    // ---- import --------------------------------------------------------------------------------------

    [Theory]
    [InlineData("reviewed.pdf")]
    [InlineData("reviewed.annotations.xml")]
    public async Task ImportAnnotations_AddsThoseOfTheSource(string source)
    {
        GivenAnnotatedPdf("final.pdf", "own");
        GivenAnnotatedPdf("reviewed.pdf", "first", "second");
        await AddReply("reviewed.pdf", (await List("reviewed.pdf"))[0].Id, "reply");
        ThenSaved(await AnnotationExportAnnotationsTool.AnnotationExportAnnotations(
            _resolver, _storage, _license, _output, new FileInput { FilePath = "reviewed.pdf" }));

        ThenSaved(await Import("final.pdf", source));

        var notes = await List("final.pdf");
        Assert.Equal(["first", "own", "second"], notes.Select(a => a.Message).Order());
        Assert.Equal("reply", Assert.Single(notes.Single(a => a.Message == "first").Replies).Comment);
    }

    [Fact]
    public async Task ImportAnnotations_WhenTheSourceHasNone_WritesNothing()
    {
        GivenAnnotatedPdf("final.pdf", "own");
        File.Copy(SamplePdfPath, PathOf("clean.pdf"));
        var before = Read("final.pdf");

        Assert.Equal("No annotations found in 'clean.pdf'.", await Import("final.pdf", "clean.pdf"));

        Assert.Equal(before, Read("final.pdf"));
    }

    // ---- where the result goes -----------------------------------------------------------------------

    [Fact]
    public async Task FileInASubfolder_IsReplacedThere()
    {
        GivenAnnotatedPdf("a.pdf", "root");
        GivenAnnotatedPdf("case1/a.pdf", "case 1");
        var root = Read("a.pdf");

        ThenSaved(await Update("case1/a.pdf", (await List("case1/a.pdf"))[0].Id, message: "changed"));

        Assert.Equal("changed", (await List("case1/a.pdf"))[0].Message);
        Assert.Equal(root, Read("a.pdf"));
    }

    [Theory]
    [InlineData("a.pdf")]
    [InlineData("../a.pdf")]
    public async Task DocumentSentAsContent_IsSavedToANewFile(string fileName)
    {
        GivenAnnotatedPdf("a.pdf", "first");
        var stored = Read("a.pdf");

        ThenSaved(await Update(
            new FileInput { FileContent = Convert.ToBase64String(stored), FileName = fileName },
            (await List("a.pdf"))[0].Id, message: "changed"));

        Assert.Equal(stored, Read("a.pdf"));
        Assert.Equal("changed", (await List("a (1).pdf"))[0].Message);
    }

    [Fact]
    public async Task SeparateOutputFolder_LeavesTheSourceAlone()
    {
        GivenOutputFolder("out");
        GivenAnnotatedPdf("a.pdf", "first");
        var source = Read("a.pdf");
        var id = (await List("a.pdf"))[0].Id;

        ThenSaved(await Update("a.pdf", id, message: "changed"));
        ThenSaved(await Update("a.pdf", id, message: "changed again"));
        ThenSaved(await AddReply("out/a.pdf", id, "in place"));

        Assert.Equal(source, Read("a.pdf"));
        Assert.Equal(["a.pdf", "out/a (1).pdf", "out/a.pdf"], Files());
        Assert.Equal("in place", Assert.Single((await List("out/a.pdf"))[0].Replies).Comment);
    }

    /// <summary>The engine saves Word documents without their password. PDF, XLSX and PPTX files keep it.</summary>
    [Fact]
    public async Task ProtectedWordDocument_IsNotSavedWithoutItsPassword()
    {
        Annotate(SampleDocxPath, "a.docx", annotator => annotator.Add(Area("first")));
        using (var merger = new GroupDocs.Merger.Merger(new MemoryStream(Read("a.docx"))))
        {
            merger.AddPassword(new GroupDocs.Merger.Domain.Options.AddPasswordOptions("secret"));
            merger.Save(PathOf("a.docx"));
        }
        var before = Read("a.docx");
        var id = (await List("a.docx", password: "secret"))[0].Id;

        Assert.Contains("without its password", await AnnotationUpdateAnnotationTool.AnnotationUpdateAnnotation(
            _resolver, _storage, _license, _output, new FileInput { FilePath = "a.docx" }, id, message: "changed", password: "secret"));

        Assert.Equal(before, Read("a.docx"));
    }

    // ---- helpers -------------------------------------------------------------------------------------

    private void GivenOutputFolder(string? name)
    {
        var path = name == null ? null : PathOf(name);
        Environment.SetEnvironmentVariable(OutputPathVariable, path);

        var options = Microsoft.Extensions.Options.Options.Create(new McpConfig());
        _storage = new LocalFileStorage(_folder, path);
        _resolver = new FileResolver(_storage, options);
        _output = new OutputHelper(_storage, options);
    }

    private void GivenAnnotatedPdf(string file, params string[] messages) =>
        Annotate(SamplePdfPath, file, annotator => annotator.Add(messages.Select(Area).ToList()));

    /// <remarks>Reads the source first: the engine locks a file that it opens by path, and other tests use the samples too.</remarks>
    private void Annotate(string source, string file, Action<Annotator> change)
    {
        using var annotator = new Annotator(new MemoryStream(File.ReadAllBytes(source)));
        change(annotator);
        Directory.CreateDirectory(Path.GetDirectoryName(PathOf(file))!);
        annotator.Save(PathOf(file));
    }

    private static AnnotationBase Area(string message) =>
        new AreaAnnotation { Message = message, Box = new Rectangle(100, 100, 200, 100) };

    private Task<string> Update(string file, int id, string? message = null, int? x = null, int? width = null) =>
        Update(new FileInput { FilePath = file }, id, message, x, width);

    private Task<string> Update(FileInput file, int id, string? message = null, int? x = null, int? width = null) =>
        AnnotationUpdateAnnotationTool.AnnotationUpdateAnnotation(
            _resolver, _storage, _license, _output, file, id, message, x, width: width);

    private Task<string> AddReply(string file, int id, string comment) =>
        AnnotationAddReplyTool.AnnotationAddReply(
            _resolver, _storage, _license, _output, new FileInput { FilePath = file }, id, comment);

    private Task<string> RemoveReplies(string file, string? replyIds = null) =>
        AnnotationRemoveRepliesTool.AnnotationRemoveReplies(
            _resolver, _storage, _license, _output, new FileInput { FilePath = file }, replyIds);

    private Task<string> RemoveAnnotations(string file, string? ids = null) =>
        AnnotationRemoveAnnotationsTool.AnnotationRemoveAnnotations(
            _resolver, _storage, _license, _output, new FileInput { FilePath = file }, ids);

    private Task<string> Import(string file, string source) =>
        AnnotationImportAnnotationsTool.AnnotationImportAnnotations(
            _resolver, _storage, _license, _output, new FileInput { FilePath = file }, new FileInput { FilePath = source });

    private async Task<Note[]> List(string file, string? password = null)
    {
        var json = await AnnotationGetAnnotationsTool.AnnotationGetAnnotations(
            _resolver, _license, new FileInput { FilePath = file }, password);
        return JsonSerializer.Deserialize<Listing>(json, JsonSerializerOptions.Web)!.Annotations;
    }

    private async Task<ReplyNote[]> Replies(string file) =>
        (await List(file)).SelectMany(a => a.Replies).ToArray();

    private static void ThenSaved(string result) => Assert.Contains("\nSaved to: ", result);

    private string PathOf(string file) => Path.Combine(_folder, file);

    private byte[] Read(string file) => File.ReadAllBytes(PathOf(file));

    private string[] Files() =>
        Directory.GetFiles(_folder, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(_folder, f).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .ToArray();

    private sealed record Listing(Note[] Annotations);

    private sealed record Note(int Id, string Message, Box? Box, ReplyNote[] Replies);

    private sealed record Box(int X, int Y, int Width, int Height);

    private sealed record ReplyNote(int Id, string Comment);
}
