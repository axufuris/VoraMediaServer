using System.Text;
using Microsoft.Extensions.Logging;
using TagLib;
using TagLib.Id3v2;
using TagLib.Mpeg4;
using TagLib.Ogg;
using File = TagLib.File;

namespace Vora.Application.Books.Scanning;

public interface IAudiobookTagReader
{
    AudiobookTags Read(string filePath);
}

public sealed class AudiobookTagReader(ILogger<AudiobookTagReader> logger) : IAudiobookTagReader
{
    private const int ShortestCommentAsDescription = 60;
    private static readonly string[] Meanings = ["com.apple.iTunes", "com.pilabor.tone", "org.libation"];

    private static readonly ReadOnlyByteVector NarratorBox = new(0xA9, (byte)'n', (byte)'r', (byte)'t');
    private static readonly ReadOnlyByteVector PublisherBox = new(0xA9, (byte)'p', (byte)'u', (byte)'b');
    private static readonly ReadOnlyByteVector SeriesBox = new(0xA9, (byte)'m', (byte)'v', (byte)'n');
    private static readonly ReadOnlyByteVector DescriptionBox = new((byte)'d', (byte)'e', (byte)'s', (byte)'c');
    private static readonly ReadOnlyByteVector LongDescriptionBox = new((byte)'l', (byte)'d', (byte)'e', (byte)'s');
    private static readonly ReadOnlyByteVector AsinBox = new((byte)'a', (byte)'s', (byte)'i', (byte)'n');
    private static readonly ReadOnlyByteVector AudibleIdBox = new((byte)'C', (byte)'D', (byte)'E', (byte)'K');

    public AudiobookTags Read(string filePath)
    {
        try
        {
            using var file = File.Create(filePath);
            var tag = file.Tag;
            var named = NamedValues(file);
            var apple = file.GetTag(TagTypes.Apple, false) as AppleTag;
            var picture = tag.Pictures.FirstOrDefault(p => p.Type == PictureType.FrontCover) ?? tag.Pictures.FirstOrDefault();

            return new AudiobookTags
            {
                Title = Text(tag.Title),
                Album = Text(tag.Album),
                Subtitle = Text(tag.Subtitle) ?? named("SUBTITLE"),
                Authors = People(tag.AlbumArtists) is { Count: > 0 } albumArtists ? albumArtists : People(tag.Performers),
                Narrators = People([Apple(apple, NarratorBox) ?? named("NARRATOR") ?? named("READER") ?? string.Empty]),
                Composers = People(tag.Composers),
                Series = named("SERIES") ?? Apple(apple, SeriesBox) ?? named("MVNM"),
                SeriesPart = named("SERIES-PART") ?? named("SERIES_PART") ?? named("PART") ?? named("MVIN"),
                Description = Apple(apple, LongDescriptionBox) ?? Apple(apple, DescriptionBox) ?? Text(tag.Description) ?? Comment(tag.Comment),
                Publisher = Apple(apple, PublisherBox) ?? Text(tag.Publisher),
                Language = named("LANGUAGE") ?? named("TLAN"),
                Genres = tag.Genres.Select(Text).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                Year = tag.Year is > 0 and < 3000 ? (int)tag.Year : null,
                Disc = tag.Disc > 0 ? (int)tag.Disc : null,
                Track = tag.Track > 0 ? (int)tag.Track : null,
                Asin = BookIdentifiers.Asin(named("ASIN")) ?? BookIdentifiers.Asin(named("AUDIBLE_ASIN"))
                    ?? BookIdentifiers.Asin(Apple(apple, AsinBox)) ?? BookIdentifiers.Asin(Apple(apple, AudibleIdBox)) ?? BookIdentifiers.Asin(named("CDEK")),
                Isbn = BookIdentifiers.Isbn13(named("ISBN")),
                Cover = picture?.Data.Data,
                CoverMimeType = picture?.MimeType
            };
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not read the tags of {FilePath}; its name is used instead.", filePath);
            return AudiobookTags.None;
        }
    }

    private static Func<string, string?> NamedValues(File file)
    {
        var apple = file.GetTag(TagTypes.Apple, false) as AppleTag;
        var id3 = file.GetTag(TagTypes.Id3v2, false) as TagLib.Id3v2.Tag;
        var xiph = file.GetTag(TagTypes.Xiph, false) as XiphComment;

        return name => Dashed(apple, name)
            ?? Dashed(apple, name.ToLowerInvariant())
            ?? Id3Value(id3, name)
            ?? Text(xiph?.GetFirstField(name));
    }

    private static string? Dashed(AppleTag? tag, string name) =>
        Meanings.Select(meaning => Text(tag?.GetDashBox(meaning, name))).FirstOrDefault(value => value != null);

    private static string? Comment(string? value) => Text(value) is { Length: >= ShortestCommentAsDescription } comment ? comment : null;

    private static string? Id3Value(TagLib.Id3v2.Tag? tag, string name)
    {
        if (tag == null) return null;
        if (name.Length == 4 && name.All(char.IsAsciiLetterUpper) && Text(tag.GetTextAsString(name)) is { } frame) return frame;
        return Text(tag.GetFrames<UserTextInformationFrame>()
            .FirstOrDefault(f => string.Equals(f.Description, name, StringComparison.OrdinalIgnoreCase))?.Text.FirstOrDefault());
    }

    private static string? Apple(AppleTag? tag, ReadOnlyByteVector box)
    {
        if (tag == null) return null;
        var text = Text(tag.GetText(box).FirstOrDefault());
        if (text != null) return text;
        var raw = tag.DataBoxes(box).FirstOrDefault()?.Data;
        return raw is { Count: > 0 } ? Text(Encoding.UTF8.GetString(raw.Data).Trim('\0')) : null;
    }

    private static IReadOnlyList<string> People(IEnumerable<string> names) =>
        BookNames.SplitPeople(string.Join("; ", names.Where(n => !string.IsNullOrWhiteSpace(n))));

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
