// Translated from behavioral/sns__sqs/check_message_body_exists_true_matches_only_a_leaf_value.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.message-body-exists-true-matches-only-a-leaf-value</summary>
[Category("AwsEvaluationSuite")]
public sealed class MessageBodyExistsTrueMatchesOnlyALeafValue
{
    private const string Check = "message-body-exists-true-matches-only-a-leaf-value";

    /// <summary>
    /// Under MessageBody scope <c>exists: true</c> applies to leaf values only: a body whose key holds
    /// a scalar is delivered, and one whose key holds a nested object is withheld.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.message-body-exists-true-matches-only-a-leaf-value")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        JsonNode Policy() => new JsonObject { ["order"] = new JsonArray(new JsonObject { ["exists"] = true }) };
        // json.dumps's separators.
        const string leaf = "{\"order\": \"ord-1\"}";
        const string node = "{\"order\": {\"id\": \"ord-1\"}}";
        var got = await FilterDeliveries(ctx, Check, "MessageBody",
        [
            ("leaf", Policy(), new PublishRequest { Message = leaf }),
            ("node", Policy(), new PublishRequest { Message = node }),
        ], new HashSet<string> { "leaf" });

        Ensure(got["leaf"].SequenceEqual([leaf]), $"exists:true must deliver a body whose key is a leaf; got {Py.Repr(got["leaf"])}");
        Ensure(got["node"].Count == 0,
            $"exists:true must not match an intermediate object node; the queue received {Py.Repr(got["node"])}");
    }
}
