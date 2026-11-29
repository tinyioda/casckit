using CascKit;

namespace CascKit.Tests;

public class CascStorageTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("casckit-tests-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* best-effort cleanup */ }
    }

    // ".build.info" is a plain, publicly documented pipe-delimited table - this is a synthetic
    // fixture written to match that generic shape, not any real storage's actual data.
    private void WriteBuildInfo(string content) => File.WriteAllText(Path.Combine(_root, ".build.info"), content);

    [Fact]
    public void ListProducts_SingleProductRow_ReturnsOneEntry()
    {
        WriteBuildInfo(
            "Branch!STRING:0|Active!DEC:1|Product!STRING:0|Version!STRING:0\n" +
            "us|1||1.2.3.456\n");

        var products = CascStorage.ListProducts(_root);

        Assert.Single(products);
        Assert.Equal("", products[0].Product);
        Assert.Equal("us", products[0].Branch);
        Assert.Equal("1.2.3.456", products[0].Version);
    }

    [Fact]
    public void ListProducts_MultipleProductRows_ReturnsAllOfThem()
    {
        WriteBuildInfo(
            "Branch!STRING:0|Product!STRING:0|Version!STRING:0\n" +
            "us|productone|1.0.0.1\n" +
            "eu|producttwo|2.0.0.2\n");

        var products = CascStorage.ListProducts(_root);

        Assert.Equal(2, products.Count);
        Assert.Equal("productone", products[0].Product);
        Assert.Equal("us", products[0].Branch);
        Assert.Equal("producttwo", products[1].Product);
        Assert.Equal("eu", products[1].Branch);
    }

    [Fact]
    public void ListProducts_NoProductColumn_ReturnsEmpty()
    {
        WriteBuildInfo(
            "Branch!STRING:0|Version!STRING:0\n" +
            "us|1.0.0.1\n");

        var products = CascStorage.ListProducts(_root);

        Assert.Empty(products);
    }

    [Fact]
    public void ListProducts_MissingBuildInfoFile_ReturnsEmpty()
    {
        var products = CascStorage.ListProducts(_root);
        Assert.Empty(products);
    }

    [Fact]
    public void ListProducts_EmptyBuildInfoFile_ReturnsEmpty()
    {
        WriteBuildInfo("");
        var products = CascStorage.ListProducts(_root);
        Assert.Empty(products);
    }

    [Fact(Skip =
        "CascStorage.Open()/GetInfo() need a real local CASC storage (CASCHandler.OpenLocalStorage " +
        "requires genuine encoded root/encoding/index data) - there's no way to synthesize a valid " +
        "one, and bundling real game data as a test fixture is explicitly out of scope. These paths " +
        "were exercised manually against real local storage during development instead; only the " +
        "text-based ListProducts() API above is independently unit-testable without one.")]
    public void Open_And_GetInfo_RequireRealStorage_NotCoveredByUnitTests()
    {
    }
}
