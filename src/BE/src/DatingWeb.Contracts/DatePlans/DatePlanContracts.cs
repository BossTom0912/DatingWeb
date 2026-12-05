using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DatingWeb.Contracts.Common;

namespace DatingWeb.Contracts.DatePlans;

public sealed class NullableUtcDateTimeJsonConverter : JsonConverter<DateTime?>
{
    // Strict ISO 8601 extended datetime whitelist: requires full date + 'T' + time,
    // rejects time-only ("12:30:00"), slash dates ("01/02/2026"), and date-only strings.
    private static readonly string[] AllowedIsoDateTimeFormats =
    [
        "yyyy-MM-dd'T'HH:mm:ssK",
        "yyyy-MM-dd'T'HH:mm:ss.fK",
        "yyyy-MM-dd'T'HH:mm:ss.ffK",
        "yyyy-MM-dd'T'HH:mm:ss.fffK",
        "yyyy-MM-dd'T'HH:mm:ss.ffffK",
        "yyyy-MM-dd'T'HH:mm:ss.fffffK",
        "yyyy-MM-dd'T'HH:mm:ss.ffffffK",
        "yyyy-MM-dd'T'HH:mm:ss.fffffffK",
        "yyyy-MM-dd'T'HH:mmK",
        "yyyy-MM-dd'T'HH:mm:ss",
        "yyyy-MM-dd'T'HH:mm:ss.f",
        "yyyy-MM-dd'T'HH:mm:ss.ff",
        "yyyy-MM-dd'T'HH:mm:ss.fff",
        "yyyy-MM-dd'T'HH:mm:ss.ffff",
        "yyyy-MM-dd'T'HH:mm:ss.fffff",
        "yyyy-MM-dd'T'HH:mm:ss.ffffff",
        "yyyy-MM-dd'T'HH:mm:ss.fffffff",
        "yyyy-MM-dd'T'HH:mm"
    ];

    public override DateTime? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException("Expected an ISO 8601 datetime string.");
        }

        var raw = reader.GetString();
        if (string.IsNullOrEmpty(raw))
        {
            return null;
        }

        if (!DateTimeOffset.TryParseExact(
                raw,
                AllowedIsoDateTimeFormats,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var parsed))
        {
            throw new JsonException("Invalid ISO 8601 datetime format.");
        }

        return DateTime.SpecifyKind(parsed.UtcDateTime, DateTimeKind.Utc);
    }

    public override void Write(Utf8JsonWriter writer, DateTime? value, JsonSerializerOptions options)
    {
        if (!value.HasValue)
        {
            writer.WriteNullValue();
            return;
        }

        var utc = value.Value.Kind switch
        {
            DateTimeKind.Utc => value.Value,
            DateTimeKind.Local => value.Value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value.Value, DateTimeKind.Utc)
        };

        writer.WriteStringValue(utc.ToString("O", CultureInfo.InvariantCulture));
    }
}

public sealed class DatePlanQuery : PagedQuery
{
    public string? Search { get; init; }
    public string? Status { get; init; }
    public bool IncludeArchived { get; init; }
    public DateOnly? FromDate { get; init; }
    public DateOnly? ToDate { get; init; }
    public Guid? CoupleId { get; init; }
}

public sealed record CreateDatePlanRequest(
    string? Title,
    string? Description = null,
    [property: JsonConverter(typeof(NullableUtcDateTimeJsonConverter))] DateTime? PlannedAt = null,
    string? LocationName = null,
    decimal? BudgetAmount = null,
    string? CurrencyCode = null,
    Guid? CoverFileId = null,
    string? Status = null,
    IReadOnlyList<string>? Locations = null);

public sealed record UpdateDatePlanRequest(
    string? Title,
    string? Description = null,
    [property: JsonConverter(typeof(NullableUtcDateTimeJsonConverter))] DateTime? PlannedAt = null,
    string? LocationName = null,
    decimal? BudgetAmount = null,
    string? CurrencyCode = null,
    Guid? CoverFileId = null,
    IReadOnlyList<string>? Locations = null);

public sealed record TransitionDatePlanStatusRequest(string? Status);

public sealed record CreateDatePlanActivityRequest(
    string? Title,
    string? StartTime,
    string? EndTime = null,
    string? Description = null,
    string? LocationName = null,
    int? SortOrder = null,
    string? StartAt = null,
    string? EndAt = null);

public sealed record UpdateDatePlanActivityRequest(
    string? Title,
    string? StartTime,
    string? EndTime = null,
    string? Description = null,
    string? LocationName = null,
    int? SortOrder = null,
    string? StartAt = null,
    string? EndAt = null);

public sealed record CreateDatePlanChecklistItemRequest(
    string? Title = null,
    string? Text = null,
    int? SortOrder = null);

public sealed record UpdateDatePlanChecklistItemRequest(
    string? Title = null,
    string? Text = null,
    int? SortOrder = null);

public sealed record CompleteDatePlanChecklistItemRequest(bool? IsCompleted = null);

public sealed record CreateDatePlanDiaryNoteRequest(
    string? Content,
    string? Mood = null,
    string? Visibility = null);

public sealed record UpdateDatePlanDiaryNoteRequest(
    string? Content,
    string? Mood = null,
    string? Visibility = null);

public sealed record DatePlanActivityResponse(
    Guid Id,
    Guid DatePlanId,
    string StartTime,
    string? EndTime,
    string Title,
    string? Description,
    string? LocationName,
    int SortOrder);

public sealed record DatePlanChecklistItemResponse(
    Guid Id,
    Guid DatePlanId,
    string Title,
    bool IsCompleted,
    DateTime? CompletedAt,
    int SortOrder,
    byte ProgressPercent);

public sealed record DatePlanDiaryNoteResponse(
    Guid Id,
    Guid DatePlanId,
    Guid UserId,
    string? Mood,
    string Content,
    string Visibility,
    DateTime WrittenAt,
    DateTime? UpdatedAt);

public sealed record DatePlanSummaryResponse(
    Guid Id,
    Guid CoupleId,
    string Title,
    string? Description,
    DateTime PlannedAt,
    DateOnly PlannedLocalDate,
    string TimeZoneId,
    string? LocationName,
    decimal? BudgetAmount,
    string? CurrencyCode,
    Guid? CoverFileId,
    string? CoverUrl,
    string Status,
    byte ProgressPercent,
    Guid CreatedByUserId,
    Guid? UpdatedByUserId,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    int ActivityCount,
    int ChecklistTotalCount,
    int ChecklistCompletedCount,
    int VisibleDiaryNoteCount,
    IReadOnlyList<string>? Locations = null,
    LinkedPiggyGoalSummary? LinkedPiggyGoal = null);

public sealed record LinkedPiggyGoalSummary(
    Guid GoalId,
    decimal CurrentAmount,
    decimal TargetAmount,
    string CurrencyCode,
    string Status);

public sealed record DatePlanDetailResponse(
    Guid Id,
    Guid CoupleId,
    string Title,
    string? Description,
    DateTime PlannedAt,
    DateOnly PlannedLocalDate,
    string TimeZoneId,
    string? LocationName,
    decimal? BudgetAmount,
    string? CurrencyCode,
    Guid? CoverFileId,
    string? CoverUrl,
    string Status,
    byte ProgressPercent,
    Guid CreatedByUserId,
    Guid? UpdatedByUserId,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    IReadOnlyList<DatePlanActivityResponse> Activities,
    IReadOnlyList<DatePlanChecklistItemResponse> ChecklistItems,
    IReadOnlyList<DatePlanDiaryNoteResponse> DiaryNotes,
    IReadOnlyList<string>? Locations = null,
    LinkedPiggyGoalSummary? LinkedPiggyGoal = null);
