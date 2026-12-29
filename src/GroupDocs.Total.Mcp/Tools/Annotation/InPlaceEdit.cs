using GroupDocs.Annotation;
using GroupDocs.Mcp.Core;

namespace GroupDocs.Total.Mcp.Tools.Annotation;

/// <summary>Shared by the tools that change a document and save it over the file it was read from.</summary>
internal static class InPlaceEdit
{
    private static readonly SemaphoreSlim Turn = new(1, 1);

    /// <summary>
    /// Waits until no other edit is running. Agents send several calls at once ("reply to every comment"), and edits of
    /// one file that overlap fail or lose changes. Call it before opening the document, and dispose the result at the end.
    /// </summary>
    public static async Task<IDisposable> BeginAsync()
    {
        await Turn.WaitAsync();
        return new Edit();
    }

    /// <summary>
    /// Saves a changed document over the file it was read from.
    /// Writes a new file, and never over an existing one, when there is nothing to replace: the document was sent as
    /// content, or GROUPDOCS_MCP_OUTPUT_PATH sends results to a folder that the source is not in.
    /// </summary>
    public static Task<string> SaveInPlaceAsync(this IFileStorage storage, ResolvedFile source, byte[] bytes, string? password)
    {
        if (!string.IsNullOrEmpty(password) && IsProtected(source.Stream) && !IsProtected(new MemoryStream(bytes)))
            throw new InvalidOperationException(
                "The engine would save this document without its password, so nothing was saved. Remove the password first.");

        // FileName has no folder: with it, a file from a subfolder would replace one of the same name in the storage root.
        var sourcePath = (source.Stream as FileStream)?.Name;

        // The source is still open for reading, and an open file cannot be replaced.
        source.Dispose();

        return sourcePath != null && IsInOutputFolder(sourcePath)
            ? storage.WriteFileAsync(sourcePath, bytes, rewrite: true)
            : storage.WriteFileAsync(Path.GetFileName(source.FileName), bytes, rewrite: false);
    }

    private static bool IsInOutputFolder(string path)
    {
        var outputFolder = Environment.GetEnvironmentVariable("GROUPDOCS_MCP_OUTPUT_PATH");
        if (outputFolder == null)
            return true; // Results go to the storage folder, where the source is.

        var relativePath = Path.GetRelativePath(outputFolder, path);
        return !Path.IsPathRooted(relativePath) && !relativePath.StartsWith("..", StringComparison.Ordinal);
    }

    /// <summary>Word documents lose their password when the engine saves them. PDF, XLSX and PPTX files keep it.</summary>
    private static bool IsProtected(Stream document)
    {
        document.Position = 0;
        try
        {
            using var annotator = new Annotator(document);
            annotator.Get();
            return false;
        }
        catch (Exception)
        {
            return true;
        }
    }

    private sealed class Edit : IDisposable
    {
        public void Dispose() => Turn.Release();
    }
}
