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
            var head = term.Split('[', 2)[0].Split('.', 2)[0];
            switch (head)
            {
                case "bv" or "bestvideo": video++; break;
                case "ba" or "bestaudio": audio++; break;
                default: throw new ArgumentException("MediaOptions.StreamTopology");
            }
        }
        return (video, audio);
    }
}
