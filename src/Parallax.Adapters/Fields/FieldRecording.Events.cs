using System.Security.Cryptography;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.Core.Fields;
using static Parallax.Adapters.BoundedFiles;

namespace Parallax.Adapters.Fields;

public sealed partial class FieldRecording
{
    private const string EventFile = "events.ndjson";

    // Each terminal produces at most one receipt per completed three-second round.
    // The original 64 MiB allowance stays unchanged for every earlier scenario.
    private static int EventBytes(FieldScenario scenario)
    {
        int terminals = scenario.Roster.Count(u => FieldGear.Loadout(u).At("arena") != null);
        int rounds = scenario.TimeLimitSeconds * FieldScenario.TickHz / ArenaReferee.Period;
        return checked(EventLimit + terminals * rounds * 320);
    }

    // Canonical OutputFiles.Lines encoding without buffering the entire log.
    private static string StreamEvents(FieldSession session, Action<ReadOnlySpan<byte>> consume)
    {
        int remaining = EventBytes(session.Scenario);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var entry in session.Events)
        {
            var row = JsonData.Write(entry);
            if (row.Length >= remaining) throw new IOException("Recording exceeds supported file size.");
            remaining -= row.Length + 1;
            hash.AppendData(row);
            hash.AppendData("\n"u8);
            consume(row);
            consume("\n"u8);
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private void PutEvents()
    {
        using var output = new FileStream(Inside(partial, EventFile), FileMode.CreateNew, FileAccess.Write, FileShare.None);
        files.Add(EventFile, StreamEvents(game, output.Write));
    }

    private static void VerifyEvents(string directory, FieldSession session, Action<string, string> checkDigest)
    {
        string path = Inside(directory, EventFile);
        NoLinks(path);
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        long remaining = input.Length;
        if (remaining > EventBytes(session.Scenario)) throw new ValidationError("SIZE", "File exceeds the permitted size.");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[16384];
        bool equal = true;
        ReadOnlySpan<byte> ReadBlock(int count)
        {
            var bytes = buffer.AsSpan(0, count);
            input.ReadExactly(bytes);
            hash.AppendData(bytes);
            remaining -= count;
            return bytes;
        }
        void Compare(ReadOnlySpan<byte> expected)
        {
            while (equal && !expected.IsEmpty)
            {
                int size = Math.Min(expected.Length, buffer.Length);
                equal = remaining >= size && ReadBlock(size).SequenceEqual(expected[..size]);
                expected = expected[size..];
            }
        }

        string replayed = StreamEvents(session, Compare);
        // Include trailing or mismatched bytes when reporting the digest of a damaged recording.
        equal &= remaining == 0;
        while (remaining > 0) ReadBlock((int)Math.Min(remaining, buffer.Length));
        if (input.ReadByte() != -1) throw new ValidationError("SIZE", "File changed while reading.");
        string saved = Convert.ToHexStringLower(hash.GetHashAndReset());
        checkDigest(EventFile, saved);
        if (!equal) throw new ReplayError(EventFile, saved, replayed);
    }
}
