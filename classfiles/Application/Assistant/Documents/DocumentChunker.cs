using System.Security.Cryptography;
using System.Text;

namespace PropertyMaster.Application.Assistant;

/// <summary>
/// Cuts a Markdown or plain text document into chunks: first at headings, then, when a section is longer than the
/// chunk size, into pieces with a small overlap (so a sentence on a boundary is whole in one of the two pieces).
/// </summary>
public static class DocumentChunker
{
    public static IReadOnlyList<ChunkDraft> Split(string title, string content, int chunkSize = 1200, int overlap = 150)
    {
        chunkSize = Math.Max(200, chunkSize);
        overlap = Math.Clamp(overlap, 0, chunkSize / 2);

        var result = new List<ChunkDraft>();
        foreach (var (section, body) in Sections(title, content))
        {
            foreach (var piece in SplitBySize(body, chunkSize, overlap))
            {
                var embedded = EmbeddedTextOf(title, section, piece);
                result.Add(new ChunkDraft(result.Count, section, piece, embedded, HashOf(embedded)));
            }
        }
        return result;
    }

    /// <summary>
    /// Puts the chunks of one document back together as Markdown, for a document whose uploaded text was not kept.
    /// The words are all there; heading levels and blank lines may differ from the uploaded file.
    /// </summary>
    public static string Join(string title, IEnumerable<DocumentChunk> chunks)
    {
        var text = new StringBuilder($"# {title}");
        string? section = null;
        var previous = "";
        foreach (var chunk in chunks.OrderBy(c => c.ChunkIndex))
        {
            var overlap = chunk.SectionHeading == section ? OverlapLength(previous, chunk.Text) : 0;
            if (overlap > 0) text.Append(chunk.Text[overlap..]);
            else
            {
                text.Append("\n\n");
                if (chunk.SectionHeading != section && chunk.SectionHeading != title) text.Append($"## {chunk.SectionHeading}\n");
                text.Append(chunk.Text);
            }
            section = chunk.SectionHeading;
            previous = chunk.Text;
        }
        return text.Append('\n').ToString();
    }

    /// <summary>How much of the start of <paramref name="next"/> repeats the end of <paramref name="previous"/>. Short matches are chance.</summary>
    private static int OverlapLength(string previous, string next)
    {
        for (var length = Math.Min(previous.Length, next.Length); length >= 10; length--)
            if (previous.AsSpan(previous.Length - length).SequenceEqual(next.AsSpan(0, length))) return length;
        return 0;
    }

    /// <summary>The text that is sent to the embedding model. The hash covers exactly this, so a change of title or heading is a change.</summary>
    public static string EmbeddedTextOf(string title, string section, string text) =>
        string.Equals(title, section, StringComparison.Ordinal) ? $"{title}\n\n{text}" : $"{title}\n{section}\n\n{text}";

    public static string HashOf(string embeddedText) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(embeddedText))).ToLowerInvariant();

    /// <summary>Sections of a document: the text before the first heading belongs to the title; a heading with no text is dropped.</summary>
    private static IEnumerable<(string Section, string Body)> Sections(string title, string content)
    {
        var lines = content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var section = title;
        var body = new StringBuilder();
        var inFence = false;
        var found = new List<(string, string)>();

        void Flush()
        {
            var text = body.ToString().Trim();
            if (text.Length > 0) found.Add((section, text));
            body.Clear();
        }

        foreach (var line in lines)
        {
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal)) inFence = !inFence;
            if (!inFence && TryHeading(line, out var heading))
            {
                Flush();
                section = heading;
                continue;
            }
            body.AppendLine(line);
        }
        Flush();
        return found;
    }

    private static bool TryHeading(string line, out string heading)
    {
        heading = "";
        var t = line.TrimStart();
        var level = 0;
        while (level < t.Length && t[level] == '#') level++;
        if (level is < 1 or > 6 || level >= t.Length || t[level] != ' ') return false;
        heading = t[(level + 1)..].Trim().TrimEnd('#').Trim();
        return heading.Length > 0;
    }

    private static IEnumerable<string> SplitBySize(string body, int size, int overlap)
    {
        if (body.Length <= size)
        {
            yield return body;
            yield break;
        }

        var start = 0;
        while (start < body.Length)
        {
            var end = Math.Min(start + size, body.Length);
            if (end < body.Length) end = BreakPoint(body, start, end);
            var piece = body[start..end].Trim();
            if (piece.Length > 0) yield return piece;
            if (end >= body.Length) yield break;

            // The next piece starts a little before this one ended, at a word start
            var next = Math.Max(end - overlap, start + 1);
            while (next < end && !char.IsWhiteSpace(body[next - 1])) next++;
            start = Math.Max(next, start + 1);
        }
    }

    /// <summary>The best place to cut in the second half of the window: a paragraph break, else a line, else a sentence, else a space.</summary>
    private static int BreakPoint(string text, int start, int end)
    {
        var from = start + (end - start) / 2;
        foreach (var marker in new[] { "\n\n", "\n", ". ", " " })
        {
            var at = text.LastIndexOf(marker, end - 1, end - from, StringComparison.Ordinal);
            if (at >= from) return at + marker.Length;
        }
        return end;
    }
}
