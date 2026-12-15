using System.Globalization;
using SharpIpp.Protocol;
using SharpIpp.Protocol.Models;

namespace AdaptArch.Devices.Printing.Ipp;

// Turns IPP job-description attributes into the library job model.
internal static class IppJobMapper
{
    // Asked for explicitly. A printer left to its own default answers Get-Jobs with the job
    // identifier alone, and none of the messages that say why a job stopped.
    public static readonly string[] RequestedAttributes =
    [
        "job-id",
        "job-name",
        "job-state",
        "job-state-reasons",
        "job-state-message",
        "job-detailed-status-messages",
        "job-printer-state-message",
        "job-impressions",
        "job-impressions-completed",
        "date-time-at-creation",
        "date-time-at-completed",
    ];

    // "job-impressions" is integer(0:MAX), so a negative count is not one.
    private static int? Impressions(int? value) => value >= 0 ? value : null;

    // Returns null for a job without job-id: it can be neither tracked nor cancelled.
    public static PrintJobInfo? Map(
        PrinterId id,
        JobDescriptionAttributes attributes,
        IIppResponseMessage? raw = null,
        int index = 0,
        IReadOnlyList<IppAttributeSnapshot>? rawAttributes = null)
    {
        if (attributes.JobId.OrNull() is not int numericId)
        {
            return null;
        }

        var reasons = StateReasons.Read(attributes.JobStateReasons.OrNull());
        PrintJobInfo job = new(numericId.ToString(CultureInfo.InvariantCulture), id, IppJobStateMapper.Map(attributes.JobState.OrNull()))
        {
            JobName = attributes.JobName.OrNull(),
            ImpressionsCompleted = Impressions(attributes.JobImpressionsCompleted.OrNull()),
            TotalImpressions = Impressions(attributes.JobImpressions.OrNull()),
            Detail = StateReasons.Join(reasons),
            StateReasons = reasons,
            StateMessage = IppStatusMapper.Trim(attributes.JobStateMessage.OrNull()),

            // SharpIppNext does not model job-printer-state-message, which is where CUPS
            // puts the text of its own log. That text is what names a cause the state
            // reasons cannot say, so it is read from the raw answer.
            PrinterStateMessage = IppRawAttributes.ReadJobText(raw, index, "job-printer-state-message"),
            DetailedStatusMessages = IppStatusMapper.Messages(attributes.JobDetailedStatusMessages.OrNull()),
            RawAttributes = rawAttributes ?? [],
        };

        if (attributes.DateTimeAtCreation.OrNull() is DateTimeOffset created)
        {
            job.CreatedAt = created;
        }

        job.CompletedAt = attributes.DateTimeAtCompleted.OrNull();

        return job;
    }
}
