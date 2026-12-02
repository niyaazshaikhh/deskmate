using DeskMate.App.Views.Dialogs;
using DeskMate.Application;
using DeskMate.Application.Credentials;
using DeskMate.Domain;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class CredentialVaultTests
{
    private const string ProviderA = "example-provider-a";
    private const string ProviderB = "example-provider-b";
    private const string ExampleKey = "sample-credential-for-vault-tests";

    [Theory]
    [InlineData("provider")]
    [InlineData("api-2-provider")]
    [InlineData("42")]
    public void CredentialKey_RoundTripsThroughCanonicalTargetName(string key)
    {
        Assert.True(CredentialKeyNormalizer.TryGetTargetName(key, out var target));
        Assert.Equal($"DeskMate:Provider:{key}", target);
        Assert.True(CredentialKeyNormalizer.TryGetCredentialKey(target, out var roundTrip));
        Assert.Equal(key, roundTrip);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Provider")]
    [InlineData("provider--key")]
    [InlineData("provider*")]
    [InlineData("provider?")]
    [InlineData("provider\n")]
    [InlineData("pro\0vider")]
    [InlineData("con")]
    public void CredentialKey_RejectsInvalidSlugsAndTargets(string key)
    {
        Assert.False(CredentialKeyNormalizer.TryGetTargetName(key, out _));
        Assert.False(CredentialKeyNormalizer.TryGetCredentialKey($"DeskMate:Provider:{key}", out _));
        Assert.False(CredentialKeyNormalizer.TryGetCredentialKey("OtherApp:Provider:valid", out _));
    }

    [Fact]
    public void Vault_RejectsBlankInvalidAndOversizedSecretsByUtf8ByteCount()
    {
        var vault = new InMemoryCredentialVault();
        var maxSize = new string('é', CredentialKeyNormalizer.MaxSecretBytes / 2);
        Assert.True(vault.TrySaveSecret(ProviderA, maxSize, out var error));
        Assert.Null(error);

        foreach (var invalid in new[] { "  ", maxSize + "a", "\ud800" })
        {
            Assert.False(vault.TrySaveSecret(ProviderA, invalid, out error));
            Assert.False(string.IsNullOrWhiteSpace(error));
        }

        Assert.True(vault.TryGetSecret(ProviderA, out var stored));
        Assert.Equal(maxSize, stored);
        Assert.False(vault.TryDeleteSecret(ProviderB, out error));
        Assert.Null(error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Store_HydratesCredentialMetadataAndRemovesOnlyTheChosenProvider(bool osBacked)
    {
        ICredentialVault vault = osBacked ? new TestOsVault() : new InMemoryCredentialVault();
        using (var store = new MockUiStateStore(NullUserPreferencesStore.Instance, catalogService: null, credentialVault: vault))
        {
            store.MarkModelDisclosureAcknowledged("example-a-guided");
            Assert.True(store.SaveProviderCredential(ProviderA, ExampleKey, out var error));
            Assert.Null(error);
            Assert.False(store.HasAcknowledgedModelDisclosure("example-a-guided"));
            Assert.True(store.SaveProviderCredential(ProviderB, ExampleKey, out _));
        }

        Assert.True(vault.TryGetSecret(ProviderA, out var persisted));
        Assert.Equal(ExampleKey, persisted);
        using var restarted = new MockUiStateStore(NullUserPreferencesStore.Instance, catalogService: null, credentialVault: vault);
        Assert.Equal(new[] { ProviderA, ProviderB }, restarted.ConfiguredCredentials.Select(item => item.ProviderId));
        Assert.All(restarted.ConfiguredCredentials, item => Assert.Equal(osBacked
            ? "Configured · Stored in Windows Credential Manager"
            : "Configured (preview · in-memory only)", item.StatusLabel));
        Assert.True(restarted.TryGetProviderSecret(ProviderA, out var hydrated));
        Assert.Equal(ExampleKey, hydrated);
        restarted.MarkModelDisclosureAcknowledged("example-a-guided");
        restarted.MarkModelDisclosureAcknowledged("example-b-guided");

        Assert.True(restarted.RemoveProviderCredential(ProviderA, out _));
        Assert.False(vault.HasSecret(ProviderA));
        Assert.False(restarted.TryGetProviderSecret(ProviderA, out _));
        Assert.False(restarted.HasAcknowledgedModelDisclosure("example-a-guided"));
        Assert.True(restarted.HasAcknowledgedModelDisclosure("example-b-guided"));
        Assert.Equal(ProviderB, Assert.Single(vault.ListStoredCredentialKeys()));
    }

    [Fact]
    public void Store_CredentialNeverEntersSettingsJson()
    {
        var directory = Directory.CreateTempSubdirectory("DeskMateVaultTests-");
        try
        {
            var path = Path.Combine(directory.FullName, "settings.json");
            var vault = new InMemoryCredentialVault();
            using var preferences = new JsonFileUserPreferencesStore(path, TimeSpan.FromHours(1));
            using var store = new MockUiStateStore(preferences, catalogService: null, credentialVault: vault);
            Assert.True(store.SaveProviderCredential(ProviderA, ExampleKey, out _));
            Assert.False(File.Exists(path));

            store.SetTheme(AppearanceTheme.Dark);
            store.MarkModelDisclosureAcknowledged("example-a-guided");
            Assert.True(store.FlushPreferences());
            Assert.DoesNotContain(ExampleKey, File.ReadAllText(path), StringComparison.Ordinal);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void Store_PreservesCredentialAndDisclosureWhenVaultRejectsMutation()
    {
        var vault = new TestOsVault();
        using var store = new MockUiStateStore(NullUserPreferencesStore.Instance, catalogService: null, credentialVault: vault);
        Assert.True(store.SaveProviderCredential(ProviderA, ExampleKey, out _));
        store.MarkModelDisclosureAcknowledged("example-a-guided");
        var notifications = 0;
        store.CredentialsChanged += () => notifications++;
        vault.RejectMutations = true;

        var rejected = ApiKeySetupLogic.TryValidateAndSave(store, ProviderA, "replacement+/=");
        Assert.False(rejected.Succeeded);
        Assert.Equal(TestOsVault.Rejection, rejected.Message);
        Assert.False(store.RemoveProviderCredential(ProviderA, out var error));
        Assert.Equal(TestOsVault.Rejection, error);
        Assert.True(store.TryGetProviderSecret(ProviderA, out var stored));
        Assert.Equal(ExampleKey, stored);
        Assert.True(store.HasAcknowledgedModelDisclosure("example-a-guided"));
        Assert.Equal(1, store.GetProviderCredentialRevision(ProviderA));
        Assert.Equal(0, notifications);
    }

    private sealed class TestOsVault : ICredentialVault
    {
        public const string Rejection = "Credential Manager is unavailable for this test.";
        private readonly InMemoryCredentialVault _vault = new();

        public bool IsOsBacked => true;
        public bool RejectMutations { get; set; }

        public bool TrySaveSecret(string credentialKey, string secret, out string? errorMessage)
        {
            errorMessage = Rejection;
            return !RejectMutations && _vault.TrySaveSecret(credentialKey, secret, out errorMessage);
        }

        public bool TryGetSecret(string credentialKey, out string? secret) => _vault.TryGetSecret(credentialKey, out secret);
        public bool HasSecret(string credentialKey) => _vault.HasSecret(credentialKey);
        public IReadOnlyCollection<string> ListStoredCredentialKeys() => _vault.ListStoredCredentialKeys();

        public bool TryDeleteSecret(string credentialKey, out string? errorMessage)
        {
            errorMessage = Rejection;
            return !RejectMutations && _vault.TryDeleteSecret(credentialKey, out errorMessage);
        }
    }
}
