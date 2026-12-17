using Parallax.Adapters.Planning;
using Parallax.App;

namespace Parallax.Tests.Planning;

public sealed class ApiKeyVaultTests
{
    private sealed class FakeStore : ApiKeyVault.IStore
    {
        public int Reads, Writes, Deletes;
        public string? Stored = "test-persistent";
        public bool Available = true;

        public string? Read()
        {
            Reads++;
            if (!Available) throw new DllNotFoundException();
            return Stored;
        }

        public bool Write(string key)
        {
            Writes++;
            if (!Available) return false;
            Stored = key;
            return true;
        }

        public bool Delete()
        {
            Deletes++;
            if (!Available) throw new UnauthorizedAccessException();
            Stored = null;
            return true;
        }
    }

    [Fact]
    public void SessionThenEnvironmentThenExplicitStorage()
    {
        var store = new FakeStore();
        string? environment = "test-environment";
        var vault = new ApiKeyVault.KeySession(() => environment, store);
        vault.SetSession("test-session");
        Assert.Equal("test-session", vault.Resolve());
        vault.SetSession(null);
        Assert.Equal("test-environment", vault.Resolve());
        Assert.Equal(0, store.Reads);
        environment = null;
        Assert.Equal("test-persistent", vault.Resolve());
        Assert.Equal(1, store.Reads);
        Assert.Equal(0, store.Writes);
        Assert.Equal(0, store.Deletes);
    }

    [Fact]
    public void SaveAndDeleteDoNotChangeEnvironment()
    {
        var store = new FakeStore();
        var vault = new ApiKeyVault.KeySession(() => "test-environment", store);
        Assert.True(vault.Save("test-new"));
        Assert.Equal("test-new", vault.Resolve());
        Assert.Equal("test-new", store.Stored);
        Assert.True(vault.Delete());
        Assert.Null(store.Stored);
        Assert.Equal("test-environment", vault.Resolve());
        Assert.Equal(1, store.Writes);
        Assert.Equal(1, store.Deletes);
    }

    [Fact]
    public void StoreFailureLeavesPreviousKeyUntilUserExplicitlyClearsIt()
    {
        var store = new FakeStore { Available = false };
        var vault = new ApiKeyVault.KeySession(() => null, store);
        Assert.Null(vault.Resolve());
        vault.SetSession("test-temporary");
        Assert.False(vault.Save("test-replacement"));
        Assert.Equal("test-temporary", vault.Resolve());
        Assert.Equal("test-persistent", store.Stored);
        Assert.False(vault.Delete());
        Assert.Null(vault.Resolve());
        Assert.Equal("test-persistent", store.Stored);
    }

    [Fact]
    public void NoNativeBackendStillAllowsSession()
    {
        var vault = new ApiKeyVault.KeySession(() => null, null);
        Assert.Null(vault.Resolve());
        Assert.False(vault.Save("test-valid"));
        Assert.Null(vault.Resolve());
        vault.SetSession("test-memory");
        Assert.DoesNotContain("test-memory", vault.ToString()!);
        Assert.Equal("test-memory", vault.Resolve());
        Assert.False(vault.Delete());
        Assert.Null(vault.Resolve());
    }

    [Fact]
    public void InvalidInputsDoNotReachStorageOrErrorMessage()
    {
        var store = new FakeStore();
        var vault = new ApiKeyVault.KeySession(() => "test-environment\r\n", store);
        Assert.Null(vault.Resolve());
        Assert.Equal(0, store.Reads);
        vault.SetSession("test-session");
        foreach (var input in new[] { "", "test non-token", "test-\0tail", "test-あ", new string('q', 2049) })
        {
            Assert.False(vault.Save(input));
            var error = Assert.Throws<ValidationError>(() => vault.SetSession(input));
            Assert.Equal("OPENAI_KEY", error.Code);
            if (input.Length > 0) Assert.DoesNotContain(input, error.ToString());
            Assert.Equal("test-session", vault.Resolve());
        }
        Assert.Equal(0, store.Writes);
    }
}
