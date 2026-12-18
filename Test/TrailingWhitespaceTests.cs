using System.Linq;
using Eliot.UELib.Test.Builds;
using UELib.Core;

namespace Eliot.UELib.Test;

[TestClass]
[DoNotParallelize] // UDecompilingState is static.
public class TrailingWhitespaceTests
{
    /// <summary>
    ///     Statements that aren't printed, such as the jump at the end of an if, must not leave their indention behind.
    /// </summary>
    [TestMethod]
    public void TestTrailingWhitespaceOfStatements()
    {
        using var package = PackageTestsUDK.GetScriptPackageLinker();
        package.InitializePackage();

        string[] lines = package.Objects.OfType<UFunction>()
            .Where(function => function.ExportTable != null)
            .SelectMany(function => function.Decompile().Split("\r\n"))
            .ToArray();

        Assert.AreNotEqual(0, lines.Length);
        CollectionAssert.AreEqual(System.Array.Empty<string>(), lines.Where(line => line != line.TrimEnd()).ToArray());
    }
}
