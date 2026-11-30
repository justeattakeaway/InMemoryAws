// Translated from behavioral/sns__sqs/check_message_body_filter_matches_a_key_inside_an_array_of_objects.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.message-body-filter-matches-a-key-inside-an-array-of-objects</summary>
[Category("AwsEvaluationSuite")]
public sealed class MessageBodyFilterMatchesAKeyInsideAnArrayOfObjects
{
    private const string Check = "message-body-filter-matches-a-key-inside-an-array-of-objects";

    /// <summary>
    /// A MessageBody filter policy reaches through an array of objects, as in an S3 event's
    /// Records: a key prefix and an eventName prefix under Records each deliver the matching event,
    /// and the same policies withhold an event whose Records match neither.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.message-body-filter-matches-a-key-inside-an-array-of-objects")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // json.dumps's separators.
        const string created = "{\"Records\": [{\"eventName\": \"ObjectCreated:Put\", \"s3\": {\"object\": {\"key\": \"uploads/report.csv\"}}}]}";
        const string removed = "{\"Records\": [{\"eventName\": \"ObjectRemoved:Delete\", \"s3\": {\"object\": {\"key\": \"archive/report.csv\"}}}]}";
        JsonNode ByKey() => new JsonObject
        {
            ["Records"] = new JsonObject
            {
                ["s3"] = new JsonObject { ["object"] = new JsonObject { ["key"] = new JsonArray(new JsonObject { ["prefix"] = "uploads/" }) } },
            },
        };
        JsonNode ByEvent() => new JsonObject
        {
            ["Records"] = new JsonObject { ["eventName"] = new JsonArray(new JsonObject { ["prefix"] = "ObjectCreated:" }) },
        };
        var got = await FilterDeliveries(ctx, Check, "MessageBody",
        [
            ("key-match", ByKey(), new PublishRequest { Message = created }),
            ("event-match", ByEvent(), new PublishRequest { Message = created }),
            ("key-miss", ByKey(), new PublishRequest { Message = removed }),
            ("event-miss", ByEvent(), new PublishRequest { Message = removed }),
        ], new HashSet<string> { "key-match", "event-match" });

        Ensure(got["key-match"].SequenceEqual([created]),
            $"a Records[].s3.object.key prefix policy must deliver the matching event; got {Py.Repr(got["key-match"])}");
        Ensure(got["event-match"].SequenceEqual([created]),
            $"a Records[].eventName prefix policy must deliver the matching event; got {Py.Repr(got["event-match"])}");
        Ensure(got["key-miss"].Count == 0, $"the key policy must withhold a non-matching event; got {Py.Repr(got["key-miss"])}");
        Ensure(got["event-miss"].Count == 0,
            $"the eventName policy must withhold a non-matching event; got {Py.Repr(got["event-miss"])}");
    }
}
