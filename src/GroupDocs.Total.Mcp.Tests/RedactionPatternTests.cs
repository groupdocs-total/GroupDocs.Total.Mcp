using System.Text;
using GroupDocs.Mcp.Core;
using GroupDocs.Mcp.Core.Licensing;
using GroupDocs.Mcp.Local.Storage;
using GroupDocs.Total.Mcp.Tools.Redaction;
using Moq;
using Xunit;

namespace GroupDocs.Total.Mcp.Tests;

/// <summary>
/// Covers patterns that also match an empty text, such as ".*". The engine never came back from them and used up the
/// memory, and ".*" was what <c>redaction_redact_annotations</c> used when it got no pattern.
/// </summary>
/// <remarks>These tests use the real storage and the real engine.</remarks>
public sealed class RedactionPatternTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gd_mcp_test_").FullName;
    private readonly ILicenseManager _license = Mock.Of<ILicenseManager>();
    private readonly IFileStorage _storage;
    private readonly IFileResolver _resolver;
    private readonly OutputHelper _output;

    public RedactionPatternTests()
    {
        var options = Microsoft.Extensions.Options.Options.Create(new McpConfig());
        _storage = new LocalFileStorage(_folder);
        _resolver = new FileResolver(_storage, options);
        _output = new OutputHelper(_storage, options);
        File.WriteAllBytes(Path.Combine(_folder, "a.pdf"), PdfWithNote("First line\\nSecond line"));
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task RedactAnnotations_WithoutPattern_ReplacesANoteOfSeveralLines()
    {
        Assert.Contains("status: Applied", await RedactAnnotations("a.pdf"));

        var saved = Encoding.Latin1.GetString(File.ReadAllBytes(Path.Combine(_folder, "a_redacted.pdf")));
        Assert.Contains("/Contents([REDACTED])", saved);
        Assert.DoesNotContain("Second line", saved);
    }

    [Theory]
    [InlineData(".*")]
    [InlineData(@"\d*")]
    [InlineData("(Alice|)")]
    [InlineData("^")]
    [InlineData(@"\b")]
    public async Task PatternThatMatchesAnEmptyText_IsRefused(string pattern)
    {
        var problem = $"the pattern '{pattern}' also matches an empty text";

        Assert.StartsWith($"Annotation redaction failed: {problem}", await RedactAnnotations("a.pdf", pattern));
        Assert.StartsWith($"Redaction failed: {problem}", await RedactText("a.pdf", pattern));
        Assert.Equal(["a.pdf"], Directory.GetFiles(_folder).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData(".+")]
    [InlineData(@"\bline\b")]
    [InlineData("^First.*")]
    public async Task OtherPatterns_Work(string pattern) =>
        Assert.Contains("status: Applied", await RedactAnnotations("a.pdf", pattern));

    /// <summary>Deleting asks only whether a note matches, so an empty match does no harm.</summary>
    [Fact]
    public async Task DeleteAll_AcceptsEveryPattern() =>
        Assert.Contains("Annotations deleted (status: Applied)", await RedactAnnotations("a.pdf", ".*", deleteAll: true));

    private Task<string> RedactAnnotations(string file, string? pattern = null, bool deleteAll = false) =>
        RedactionRedactAnnotationsTool.RedactionRedactAnnotations(
            _resolver, _storage, _license, _output, new FileInput { FilePath = file }, pattern, deleteAll: deleteAll);

    private Task<string> RedactText(string file, string pattern) =>
        RedactionRedactTextTool.RedactionRedactText(
            _resolver, _storage, _license, _output, new FileInput { FilePath = file }, pattern);

    private static byte[] PdfWithNote(string text)
    {
        string[] objects =
        [
            "<</Type/Catalog/Pages 2 0 R>>",
            "<</Type/Pages/Kids[3 0 R]/Count 1>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 300 300]/Resources<<>>/Annots[4 0 R]>>",
            $"<</Type/Annot/Subtype/Text/Rect[50 200 70 220]/Contents({text})>>",
        ];
        var pdf = new StringBuilder("%PDF-1.4\n");
        var table = new StringBuilder($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        for (var i = 0; i < objects.Length; i++)
        {
            table.Append($"{pdf.Length:D10} 00000 n \n");
            pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }

        var start = pdf.Length;
        pdf.Append(table).Append($"trailer\n<</Root 1 0 R/Size {objects.Length + 1}>>\nstartxref\n{start}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }
}
