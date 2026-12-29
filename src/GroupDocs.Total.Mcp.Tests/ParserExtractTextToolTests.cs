using GroupDocs.Mcp.Core;
using GroupDocs.Mcp.Core.Licensing;
using Moq;
using Xunit;

namespace GroupDocs.Total.Mcp.Tests;

public class ParserExtractTextToolTests
{
    private readonly Mock<IFileResolver> _resolver = new();
    private readonly Mock<ILicenseManager> _licenseManager = new();
    private readonly Mock<IFileStorage> _storage = new();
    private readonly OutputHelper _output;

    public ParserExtractTextToolTests()
    {
        _output = new OutputHelper(_storage.Object, Microsoft.Extensions.Options.Options.Create(new McpConfig()));
    }

    [Fact]
    public async Task ParserExtractText_WhenResolverThrows_PropagatesException()
    {
        _resolver
            .Setup(r => r.ResolveAsync(It.IsAny<FileInput>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new FileNotFoundException("missing.pdf"));

        await Assert.ThrowsAsync<FileNotFoundException>(() =>
            GroupDocs.Total.Mcp.Tools.Parser.ParserExtractTextTool.ParserExtractText(
                _resolver.Object,
                _licenseManager.Object,
                _output,
                new FileInput { FilePath = "missing.pdf" }));
    }


    [Fact]
    public async Task ParserExtractText_SetsLicense_BeforeResolving()
    {
        var sequence = new List<string>();

        _licenseManager.Setup(l => l.SetLicense()).Callback(() => sequence.Add("license"));
        _resolver
            .Setup(r => r.ResolveAsync(It.IsAny<FileInput>(), It.IsAny<CancellationToken>()))
            .Callback(() => sequence.Add("resolve"))
            .ThrowsAsync(new InvalidOperationException("short-circuit"));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            GroupDocs.Total.Mcp.Tools.Parser.ParserExtractTextTool.ParserExtractText(
                _resolver.Object,
                _licenseManager.Object,
                _output,
                new FileInput { FilePath = "missing.pdf" }));

        Assert.Equal(new[] { "license", "resolve" }, sequence);
    }

    /// <summary>
    /// The engine reads text in images with OCR. Its models are in a package of their own,
    /// GroupDocs.Parser.Assets, and this test fails when that package is left out.
    /// </summary>
    [Fact]
    public async Task ParserExtractText_Image_ReadsTheTextWithOcr()
    {
        _resolver
            .Setup(r => r.ResolveAsync(It.IsAny<FileInput>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new ResolvedFile
            {
                FileName = "scan.png",
                Stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "TestData", "scan.png"))
            });

        var result = await GroupDocs.Total.Mcp.Tools.Parser.ParserExtractTextTool.ParserExtractText(
            _resolver.Object,
            _licenseManager.Object,
            _output,
            new FileInput { FilePath = "scan.png" });

        Assert.Contains("Consulting Services Agreement", result);
    }
}
