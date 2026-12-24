using Camembert.Core.Services;

namespace Camembert.Core.Tests;

public class NtfsMetafilesTests
{
    [Theory]
    [InlineData("$MFT", true)]
    [InlineData("$Extend", true)]
    [InlineData("$Recycle.Bin", false)]
    [InlineData("$WinREAgent", false)]
    [InlineData("pagefile.sys", false)]
    public void Only_the_internal_files_of_ntfs_are_recognised(string name, bool expected) =>
        Assert.Equal(expected, NtfsMetafiles.Contains(name));
}
