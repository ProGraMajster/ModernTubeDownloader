using System.Text.Json.Serialization;

namespace ModernTubeDownloader.Models;

public sealed record VodSchedule(
    [property: JsonRequired] DateTimeOffset DueUtc,
    [property: JsonRequired] string TimeZoneId,
    [property: JsonRequired] int OffsetMinutes)
{
    internal DateTimeOffset OriginalTime => DueUtc.ToOffset(TimeSpan.FromMinutes(OffsetMinutes));

    internal static IReadOnlyList<TimeSpan> ValidOffsets(DateTime local, TimeZoneInfo zone)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local)) return [];
        return zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).OrderDescending().ToArray() : [zone.GetUtcOffset(local)];
    }

    internal static VodSchedule FromLocal(DateTime local, TimeZoneInfo zone, TimeSpan? explicitlySelectedOffset = null)
    {
        var choices = ValidOffsets(local, zone);
        var offset = explicitlySelectedOffset ?? (choices.Count == 1 ? choices[0] : throw new ArgumentException("Queue.Schedule.Offset"));
        if (!choices.Contains(offset)) throw new ArgumentException("Queue.Schedule.Offset");
        return new(new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), offset).ToUniversalTime(),
            zone.Id, (int)offset.TotalMinutes);
    }

    internal bool IsValid => DueUtc != default && DueUtc.Offset == TimeSpan.Zero && TimeZoneId is { Length: > 0 and <= 200 } &&
        !TimeZoneId.Any(char.IsControl) && OffsetMinutes is >= -840 and <= 840 &&
        DueUtc.UtcTicks + TimeSpan.FromMinutes(OffsetMinutes).Ticks >= DateTime.MinValue.Ticks &&
        DueUtc.UtcTicks + TimeSpan.FromMinutes(OffsetMinutes).Ticks <= DateTime.MaxValue.Ticks;
}
