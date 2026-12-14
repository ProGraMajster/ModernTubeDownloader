namespace ModernTubeDownloader.Core.YtDlp;

public enum YtDlpFormatAvailability { Selected, Skip }
public enum MediaStreamKind { Video, Audio, Subtitle, Other }

public sealed record MediaStreamDescriptor(int Index, MediaStreamKind Kind, string? Codec, string? Language,
    string? Title, bool Default, bool Forced);

public sealed record YtDlpStreamIntent(bool? Video = null, bool? Audio = null, YtDlpFormatAvailability? Availability = null)
{
    public bool Multiple => Video == true || Audio == true;

    internal static YtDlpStreamIntent? Freeze(YtDlpStreamIntent? intent)
    {
        if (intent?.Availability is { } availability && !Enum.IsDefined(availability))
            throw new ArgumentException("MediaOptions.InvalidChoice");
        return intent == new YtDlpStreamIntent() ? null : intent;
    }

    public static (int Video, int Audio) Expected(string selection)
    {
        var terms = selection.Split('+');
        var video = 0;
        var audio = 0;
        foreach (var term in terms)
        {
            var head = Selector(term);
            switch (head)
            {
                case "bv" or "bestvideo": video++; break;
                case "ba" or "bestaudio": audio++; break;
                default: throw new ArgumentException("MediaOptions.StreamTopology");
            }
        }
        return (video, audio);
    }

    public static string?[] SelectedAudioLanguages(string selection) => selection.Split('+')
        .Where(term => Selector(term) is "ba" or "bestaudio")
        .Select(term => term.Split('[').Skip(1).FirstOrDefault(clause => clause.StartsWith("language=", StringComparison.Ordinal)) is { } clause
            ? Language(clause) : null).ToArray();

    private static string Selector(string term) => term.Split('[', 2)[0].Split('.', 2)[0];

    private static string? Language(string clause)
    {
        var value = clause["language=".Length..].TrimEnd(']');
        return value is { Length: >= 2 and <= 12 } && value.Split('-').All(part => part.Length > 0 && part.All(char.IsAsciiLetterOrDigit))
            ? value.ToLowerInvariant() : null;
    }
}
