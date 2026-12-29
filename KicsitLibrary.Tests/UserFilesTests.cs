using KicsitLibrary.Core.Helpers;

namespace KicsitLibrary.Tests;

public sealed class UserFilesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("kicsit-files-").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void ForbiddenDocuments_UseTheFirstFallbackThatWorks()
    {
        var first = Path.Combine(_folder, "first");
        var second = Path.Combine(_folder, "second");

        Assert.Equal("documents", UserFiles.Choose("documents", [first, second], _ => true));
        Assert.Equal(second, UserFiles.Choose("documents", [first, second], folder => folder == second));
        Assert.Equal("documents", UserFiles.Choose("documents", [first, second], _ => false));

        // Files that are already in a fallback are not left behind when Documents works again.
        Directory.CreateDirectory(second);
        Assert.Equal(second, UserFiles.Choose("documents", [first, second], _ => true));
    }

    [Fact]
    public void EnsureFolder_CreatesTheFolderOrExplainsTheProblem()
    {
        var target = Path.Combine(_folder, "new", "deep");
        UserFiles.EnsureFolder(target);
        Assert.Empty(Directory.GetFiles(target));

        var file = Path.Combine(_folder, "file");
        File.WriteAllText(file, "x");
        var problem = Assert.Throws<IOException>(() => UserFiles.EnsureFolder(Path.Combine(file, "below")));
        Assert.Contains("Ransomware protection", problem.Message);
    }
}
