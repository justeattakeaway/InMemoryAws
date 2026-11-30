// Translated from behavioral/sns__sqs/check_message_body_exists_true_matches_null_and_empty_values.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.message-body-exists-true-matches-null-and-empty-values</summary>
[Category("AwsEvaluationSuite")]
public sealed class MessageBodyExistsTrueMatchesNullAndEmptyValues
{
    private const string Check = "message-body-exists-true-matches-null-and-empty-values";

    /// <summary>
    /// Under MessageBody scope <c>exists: true</c> is a presence test, not a value test: a key holding
    /// a null or an empty string is delivered exactly like one holding a non-empty value, and only a
    /// body that omits the key entirely is withheld.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.message-body-exists-true-matches-null-and-empty-values")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        JsonNode Policy() => new JsonObject { ["store"] = new JsonArray(new JsonObject { ["exists"] = true }) };
        // json.dumps's separators.
        const string present = "{\"store\": \"fans\"}";
        const string @null = "{\"store\": null}";
        const string empty = "{\"store\": \"\"}";
        const string absent = "{\"other\": \"x\"}";
        var got = await FilterDeliveries(ctx, Check, "MessageBody",
        [
            ("present", Policy(), new PublishRequest { Message = present }),
            ("null", Policy(), new PublishRequest { Message = @null }),
            ("empty", Policy(), new PublishRequest { Message = empty }),
            ("absent", Policy(), new PublishRequest { Message = absent }),
        ], new HashSet<string> { "present", "null", "empty" });

        Ensure(got["present"].SequenceEqual([present]), $"a non-empty value must be delivered; got {Py.Repr(got["present"])}");
        Ensure(got["null"].SequenceEqual([@null]), $"a null-valued key must satisfy exists:true; got {Py.Repr(got["null"])}");
        Ensure(got["empty"].SequenceEqual([empty]), $"an empty-string-valued key must satisfy exists:true; got {Py.Repr(got["empty"])}");
        Ensure(got["absent"].Count == 0,
            $"a body that omits the key entirely must not satisfy exists:true; the queue received {Py.Repr(got["absent"])}");
    }
}
