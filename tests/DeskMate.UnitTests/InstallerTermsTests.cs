using DeskMate.App.Views.Installer;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class InstallerTermsTests
{
    [Fact]
    public void ReadBundledTerms_RequiresAReadableNonemptyFileInTheBundle()
    {
        var directory = Directory.CreateTempSubdirectory("DeskMateInstallerTerms-").FullName;
        var termsPath = Path.Combine(directory, "TERMS.md");
        try
        {
            Assert.Null(InstallerWindow.ReadBundledTerms(directory));
            Directory.CreateDirectory(termsPath);
            Assert.Null(InstallerWindow.ReadBundledTerms(directory));
            Directory.Delete(termsPath);

            File.WriteAllText(termsPath, " \r\n");
            Assert.Null(InstallerWindow.ReadBundledTerms(directory));

            File.WriteAllBytes(termsPath, [0xff]);
            Assert.Null(InstallerWindow.ReadBundledTerms(directory));

            const string terms = "# DeskMate installer test terms\n\nTerms fixture for this test.";
            File.WriteAllText(termsPath, terms);
            Assert.Equal(terms, InstallerWindow.ReadBundledTerms(directory));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
