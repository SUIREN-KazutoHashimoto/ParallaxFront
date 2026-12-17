using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Parallax.App;

[assembly: InternalsVisibleTo("Parallax.Tests")]

namespace Parallax.Adapters.Planning;

/// <summary>
/// Process-only by default. Save and Delete are explicit user actions, never triggered by
/// scenarios. Resolve only for a requested OpenAI operation. OS calls can prompt for unlock.
/// </summary>
public static class ApiKeyVault
{
    private static readonly KeySession Current = new(
        () => Environment.GetEnvironmentVariable("OPENAI_API_KEY"),
        OperatingSystem.IsWindows() ? new WindowsStore() : OperatingSystem.IsLinux() ? new SecretService() : null);

    public static string? Resolve() => Current.Resolve();
    public static void SetSession(string? key) => Current.SetSession(key);
    public static bool Save(string key) => Current.Save(key);
    public static bool Delete() => Current.Delete();

    internal interface IStore
    {
        string? Read();
        bool Write(string key);
        bool Delete();
    }

    // Test instances inject both sources so tests never inspect workstation credentials.
    internal sealed class KeySession(Func<string?> environment, IStore? store)
    {
        private readonly object gate = new();
        private string? session;

        private static T TryStore<T>(Func<T> operation, T unavailable)
        {
            try { return operation(); }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or
                BadImageFormatException or PlatformNotSupportedException or UnauthorizedAccessException or IOException)
            {
                return unavailable;
            }
        }

        public string? Resolve()
        {
            lock (gate)
            {
                if (session != null) return session;
                string? key = environment();
                if (string.IsNullOrWhiteSpace(key)) key = TryStore(() => store?.Read(), null);
                if (key == null) return null;
                // An invalid higher-priority value must not silently bill a different account.
                try { OpenAiResponses.ValidateKey(key); }
                catch (ValidationError) { return null; }
                return key;
            }
        }

        public void SetSession(string? key)
        {
            if (key != null) OpenAiResponses.ValidateKey(key);
            lock (gate) session = key;
        }

        public bool Save(string key)
        {
            try { OpenAiResponses.ValidateKey(key); }
            catch (ValidationError) { return false; }
            lock (gate)
            {
                if (!TryStore(() => store?.Write(key) == true, false)) return false;
                session = key;
                return true;
            }
        }

        public bool Delete()
        {
            lock (gate)
            {
                session = null;
                return TryStore(() => store?.Delete() == true, false);
            }
        }
    }

    private sealed class WindowsStore : IStore
    {
        private const string Target = "ParallaxFront/OpenAI/v1";
        private const uint Generic = 1, LocalMachine = 2; // Current Windows user, no credential roaming.

        [StructLayout(LayoutKind.Sequential)]
        private struct Credential
        {
            public uint Flags, Type;
            public nint TargetName, Comment;
            public long LastWritten;
            public uint BlobSize;
            public nint Blob;
            public uint Persist, AttributeCount;
            public nint Attributes, TargetAlias, UserName;
        }

        [DllImport("advapi32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern bool CredReadW(string target, uint type, uint flags, out nint credential);
        [DllImport("advapi32.dll", ExactSpelling = true)]
        private static extern bool CredWriteW(in Credential credential, uint flags);
        [DllImport("advapi32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern bool CredDeleteW(string target, uint type, uint flags);
        [DllImport("advapi32.dll", ExactSpelling = true)]
        private static extern void CredFree(nint memory);

        public string? Read()
        {
            if (!CredReadW(Target, Generic, 0, out var p)) return null;
            try
            {
                var c = Marshal.PtrToStructure<Credential>(p);
                if (c.Blob == 0 || c.BlobSize is 0 or > 2048) return null;
                return Marshal.PtrToStringUTF8(c.Blob, (int)c.BlobSize);
            }
            finally { CredFree(p); }
        }

        public bool Write(string key)
        {
            var c = new Credential { Type = Generic, Persist = LocalMachine, BlobSize = (uint)key.Length };
            try
            {
                c.TargetName = Marshal.StringToCoTaskMemUni(Target);
                // Validated printable ASCII, one byte per character. Omit the trailing NUL.
                c.Blob = Marshal.StringToCoTaskMemUTF8(key);
                return CredWriteW(in c, 0);
            }
            finally
            {
                if (c.Blob != 0) Marshal.ZeroFreeCoTaskMemUTF8(c.Blob);
                Marshal.FreeCoTaskMem(c.TargetName);
            }
        }

        public bool Delete() => CredDeleteW(Target, Generic, 0);
    }

    // libsecret's non-variadic API. A null schema uses only our fixed application attribute.
    // No shell, plaintext fallback or external key-management command.
    private sealed class SecretService : IStore
    {
        private const string Glib = "libglib-2.0.so.0", Secret = "libsecret-1.so.0", Gio = "libgio-2.0.so.0";

        [DllImport(Glib)]
        private static extern nint g_hash_table_new_full(nint hash, nint equals, nint keyFree, nint valueFree);
        [DllImport(Glib)]
        private static extern int g_hash_table_insert(nint table, nint key, nint value);
        [DllImport(Glib)]
        private static extern void g_hash_table_unref(nint table);
        [DllImport(Glib)]
        private static extern nint g_strdup([MarshalAs(UnmanagedType.LPUTF8Str)] string text);
        [DllImport(Gio)]
        private static extern nint g_cancellable_new();
        [DllImport(Gio)]
        private static extern void g_cancellable_cancel(nint token);
        [DllImport("libgobject-2.0.so.0")]
        private static extern void g_object_unref(nint item);
        [DllImport(Secret)]
        private static extern nint secret_password_lookupv_sync(nint schema, nint attributes, nint token, nint error);
        [DllImport(Secret)]
        private static extern void secret_password_free(nint password);
        [DllImport(Secret)]
        private static extern int secret_password_storev_sync(nint schema, nint attributes, nint collection,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string label, nint password, nint token, nint error);
        [DllImport(Secret)]
        private static extern int secret_password_clearv_sync(nint schema, nint attributes, nint token, nint error);

        private static T WithAttributes<T>(Func<nint, nint, T> operation)
        {
            nint glib = NativeLibrary.Load(Glib), attributes = 0, token = 0;
            try
            {
                var free = NativeLibrary.GetExport(glib, "g_free");
                attributes = g_hash_table_new_full(NativeLibrary.GetExport(glib, "g_str_hash"),
                    NativeLibrary.GetExport(glib, "g_str_equal"), free, free);
                g_hash_table_insert(attributes, g_strdup("parallax-front-credential"), g_strdup("openai-api-v1"));
                token = g_cancellable_new();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                using var cancel = timeout.Token.Register(() => g_cancellable_cancel(token));
                return operation(attributes, token);
            }
            finally
            {
                if (token != 0) g_object_unref(token);
                if (attributes != 0) g_hash_table_unref(attributes);
                NativeLibrary.Free(glib);
            }
        }

        public string? Read() => WithAttributes((attributes, token) =>
        {
            var p = secret_password_lookupv_sync(0, attributes, token, 0);
            if (p == 0) return null;
            try { return Marshal.PtrToStringUTF8(p); }
            finally { secret_password_free(p); }
        });

        public bool Write(string key) => WithAttributes((attributes, token) =>
        {
            var p = Marshal.StringToCoTaskMemUTF8(key);
            try { return secret_password_storev_sync(0, attributes, 0, "Parallax Front (OpenAI)", p, token, 0) != 0; }
            finally { Marshal.ZeroFreeCoTaskMemUTF8(p); }
        });

        public bool Delete() => WithAttributes((attributes, token) =>
            secret_password_clearv_sync(0, attributes, token, 0) != 0);
    }
}
