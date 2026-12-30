namespace ClaudeUsage.Tests;

// A folder of its own for one test, deleted afterwards.
public sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("ai-usage-tests-").FullName;

    public string Write(string name, params string[] lines)
    {
        var file = System.IO.Path.Combine(Path, name);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        File.WriteAllLines(file, lines);
        return file;
    }

    public void Dispose()
    {
        try { Directory.Delete(Path, true); } catch { }
    }
}
