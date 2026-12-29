// Translated from behavioral/sqs/check_attribute_change_advances_last_modified_timestamp_and_keeps_created_timestamp.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.attribute-change-advances-last-modified-timestamp-and-keeps-created-timestamp</summary>
[Category("AwsEvaluationSuite")]
public sealed class AttributeChangeAdvancesLastModifiedTimestampAndKeepsCreatedTimestamp
{
    private const string Check = "attribute-change-advances-last-modified-timestamp-and-keeps-created-timestamp";
    // Allowance for the runner's clock against the service's, on top of the whole-second resolution.
    private const int SkewS = 5;

    /// <summary>
    /// CreatedTimestamp is the creation second on the live clock and never moves, while an attribute
    /// change advances LastModifiedTimestamp to the second of that change.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_GetQueueAttributes.html
    /// </summary>
    [Test]
    [DisplayName("sqs.attribute-change-advances-last-modified-timestamp-and-keeps-created-timestamp")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-qstamps-");
        var beforeCreate = Now();
        var url = await Create(ctx, sqs, name, Check, new() { ["VisibilityTimeout"] = "30" });
        var afterCreate = Now() + 1;
        Ensure(url.EndsWith($"/{ctx.Account}/{name}", StringComparison.Ordinal),
            $"CreateQueue answered a URL of {url.Length} characters that does not end in the queue path");

        var first = await Stamps(sqs, url);
        var created = Epoch(first, "CreatedTimestamp");
        var modified = Epoch(first, "LastModifiedTimestamp");
        Ensure(beforeCreate - SkewS <= created && created <= afterCreate + SkewS,
            $"CreatedTimestamp {created} is not the creation second, between {beforeCreate} and {afterCreate} on the live clock");
        Ensure(modified >= created, $"a new queue reads LastModifiedTimestamp {modified} before CreatedTimestamp {created}");

        // The stamps have whole-second resolution: let the creation second pass on the runner's clock.
        while (Now() <= afterCreate + 1)
        {
            await FidelityTime.Delay(TimeSpan.FromSeconds(0.5));
        }

        var beforeSet = Now();
        await SetAttribute(sqs, url, "VisibilityTimeout", "45");
        var afterSet = Now() + 1;

        var clock = FidelityTime.StartNew();
        var later = await Stamps(sqs, url);
        while ((later["VisibilityTimeout"] != "45" || Epoch(later, "LastModifiedTimestamp") <= modified) && clock.Elapsed.TotalSeconds < 60)
        {
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            later = await Stamps(sqs, url);
        }

        Ensure(later["VisibilityTimeout"] == "45", $"VisibilityTimeout read '{later["VisibilityTimeout"]}', expected '45'");
        var advanced = Epoch(later, "LastModifiedTimestamp");
        Ensure(advanced > modified,
            $"LastModifiedTimestamp stayed {advanced} after the attribute change; it read {modified} before it");
        Ensure(beforeSet - SkewS <= advanced && advanced <= afterSet + SkewS,
            $"LastModifiedTimestamp {advanced} is not the second of the change, between {beforeSet} and {afterSet} on the live clock");
        var kept = Epoch(later, "CreatedTimestamp");
        Ensure(kept == created, $"CreatedTimestamp moved from {created} to {kept} on an attribute change");
    }

    private static long Now() => FidelityTime.UtcNow.ToUnixTimeSeconds();

    private static Task<Dictionary<string, string>> Stamps(AmazonSQSClient sqs, string url) =>
        Attributes(sqs, url, "CreatedTimestamp", "LastModifiedTimestamp", "VisibilityTimeout");

    private static long Epoch(Dictionary<string, string> attrs, string name)
    {
        var value = attrs[name];
        Ensure(FullMatch("[0-9]+", value), $"{name} read '{value}', expected epoch seconds");
        return long.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
    }
}
