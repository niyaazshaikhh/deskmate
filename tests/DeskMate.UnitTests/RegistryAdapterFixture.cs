using System.Text.Json.Nodes;

namespace DeskMate.UnitTests;

internal static class RegistryAdapterFixture
{
    internal const string AssemblyFile = "ExampleProviderAdapter.dll";
    internal static string DirectoryPath => Path.Combine(AppContext.BaseDirectory, "Fixtures", "Registry");
    internal static string AssemblyPath => Path.Combine(DirectoryPath, AssemblyFile + ".fixture");

    internal static string CreateManifest(string sha256, string? signature, string minContractVersion = "1.0.0")
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(DirectoryPath, "manifest.json")))!.AsObject();
        var pack = root["adapterPack"]!.AsObject();
        pack["sha256"] = sha256;
        pack["minContractVersion"] = minContractVersion;
        if (signature is null)
        {
            pack.Remove("signature");
        }
        else
        {
            pack["signature"] = signature;
        }

        return root.ToJsonString();
    }
}
