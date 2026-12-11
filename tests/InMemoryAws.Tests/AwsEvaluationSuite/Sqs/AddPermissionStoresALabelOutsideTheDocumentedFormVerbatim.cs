// Translated from behavioral/sqs/check_add_permission_stores_a_label_outside_the_documented_form_verbatim.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.add-permission-stores-a-label-outside-the-documented-form-verbatim</summary>
[Category("AwsEvaluationSuite")]
public sealed class AddPermissionStoresALabelOutsideTheDocumentedFormVerbatim
{
    private const string Check = "add-permission-stores-a-label-outside-the-documented-form-verbatim";
    private const string Dotted = "Perm.with.dots";
    private static readonly string Long = string.Concat("Perm-", string.Concat(Enumerable.Repeat("ab_9", 20)))[..80] + "Z";

    /// <summary>
    /// AddPermission accepts an 81-character label and one holding periods, stores each as its
    /// statement's Sid unchanged, and RemovePermission by that exact label removes the statement.
    /// </summary>
    [Test]
    [DisplayName("sqs.add-permission-stores-a-label-outside-the-documented-form-verbatim")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-permlabel-"),
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        Ensure(Long.Length == 81, $"long label fixture is {Long.Length} characters, expected 81");

        await sqs.AddPermissionAsync(new AddPermissionRequest
        {
            QueueUrl = url, Label = Dotted, AWSAccountIds = [ctx.Account], Actions = ["ReceiveMessage"],
        });
        await sqs.AddPermissionAsync(new AddPermissionRequest
        {
            QueueUrl = url, Label = Long, AWSAccountIds = [ctx.Account], Actions = ["SendMessage"],
        });
        await PolicyBecomes(sqs, url, new() { [Dotted] = "SQS:ReceiveMessage", [Long] = "SQS:SendMessage" }, ctx);

        await sqs.RemovePermissionAsync(new RemovePermissionRequest { QueueUrl = url, Label = Dotted });
        await PolicyBecomes(sqs, url, new() { [Long] = "SQS:SendMessage" }, ctx);

        await sqs.RemovePermissionAsync(new RemovePermissionRequest { QueueUrl = url, Label = Long });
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
