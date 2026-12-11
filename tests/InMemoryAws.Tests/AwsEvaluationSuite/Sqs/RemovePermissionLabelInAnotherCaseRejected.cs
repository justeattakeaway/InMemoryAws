// Translated from behavioral/sqs/check_remove_permission_label_in_another_case_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.remove-permission-label-in-another-case-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class RemovePermissionLabelInAnotherCaseRejected
{
    private const string Check = "remove-permission-label-in-another-case-rejected";
    private const string Label = "QueueSendGrant";

    /// <summary>
    /// RemovePermission matches a label case-sensitively: the label in lower or upper case is
    /// refused as not found and the statement stays, while the exact label removes it.
    /// </summary>
    [Test]
    [DisplayName("sqs.remove-permission-label-in-another-case-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-permcase-"),
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        await sqs.AddPermissionAsync(new AddPermissionRequest
        {
            QueueUrl = url, Label = Label, AWSAccountIds = [ctx.Account], Actions = ["SendMessage"],
        });
        await PolicyBecomes(sqs, url, new() { [Label] = "SQS:SendMessage" }, ctx);

        foreach (var variant in new[] { Label.ToLowerInvariant(), Label.ToUpperInvariant() })
        {
            var error = await FidelityContext.CaptureError(() => sqs.RemovePermissionAsync(new RemovePermissionRequest { QueueUrl = url, Label = variant }));
            if (error is null)
            {
                throw Fail("RemovePermission with a differently cased label was accepted");
            }

            var expectedMessage = $"Value {variant} for parameter Label is invalid. " +
                "Reason: can't find label on existing policy.";
            Ensure(error.Code == "InvalidParameterValue" && error.Message == expectedMessage,
                $"RemovePermission with label '{variant}' answered ('{error.Code}', '{error.Message}')");
        }

        var kept = await Sids(sqs, url);
        Ensure(kept.Count == 1 && kept.GetValueOrDefault(Label) == "SQS:SendMessage",
            $"refused removals changed the policy statements to {Show(kept)}");

        await sqs.RemovePermissionAsync(new RemovePermissionRequest { QueueUrl = url, Label = Label });
        await PolicyBecomes(sqs, url, [], ctx);
    }

    /// <summary>Statement Sid -> Action of the queue's current access policy (empty when it has none).</summary>
    private static async Task<Dictionary<string, string>> Sids(AmazonSQSClient sqs, string url)
    {
        var attrs = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["Policy"] })).Attributes;
        if (attrs is null || !attrs.TryGetValue("Policy", out var policy))
        {
            return [];
        }

        using var doc = JsonDocument.Parse(policy);
        return doc.RootElement.GetProperty("Statement").EnumerateArray()
            .ToDictionary(s => s.GetProperty("Sid").GetString()!, s => s.GetProperty("Action").ToString());
    }

    private static string Show(Dictionary<string, string> sids) =>
        "{" + string.Join(", ", sids.Select(p => $"'{p.Key}': '{p.Value}'")) + "}";

    /// <summary>Poll the queue policy's Sid -> Action map until it equals want; raise otherwise.</summary>
    private static async Task PolicyBecomes(AmazonSQSClient sqs, string url, Dictionary<string, string> want, FidelityContext ctx)
    {
        var deadline = TimeSpan.FromSeconds(Math.Min(60.0, Math.Max(5.0, ctx.TimeLeftSeconds - 10.0)));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var got = await Sids(sqs, url);
            if (got.Count == want.Count && want.All(p => got.TryGetValue(p.Key, out var v) && v == p.Value))
            {
                return;
            }

            if (clock.Elapsed > deadline)
            {
                throw Fail($"policy statements never became {Show(want)}; last read {Show(got)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
