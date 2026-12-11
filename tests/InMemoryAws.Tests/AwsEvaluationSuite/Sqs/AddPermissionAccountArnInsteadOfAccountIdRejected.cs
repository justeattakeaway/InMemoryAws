// Translated from behavioral/sqs/check_add_permission_account_arn_instead_of_account_id_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.add-permission-account-arn-instead-of-account-id-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AddPermissionAccountArnInsteadOfAccountIdRejected
{
    private const string Check = "add-permission-account-arn-instead-of-account-id-rejected";

    /// <summary>
    /// AWSAccountIds takes bare account numbers: the account's root ARN in its place is refused
    /// and writes no policy, and the bare number of the same account is then granted.
    /// </summary>
    [Test]
    [DisplayName("sqs.add-permission-account-arn-instead-of-account-id-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-perm-arn-"),
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));
        var rootArn = $"arn:aws:iam::{ctx.Account}:root";

        var got = await Refusal(() => sqs.AddPermissionAsync(new AddPermissionRequest
        {
            QueueUrl = url, Label = "RootArnReceive", AWSAccountIds = [rootArn], Actions = ["ReceiveMessage"],
        }));
        var want = $"Value [{rootArn}] for parameter PrincipalId is invalid. Reason: Unable to verify.";
        Ensure(got == ("InvalidParameterValue", want),
            $"AddPermission naming the account by its root ARN answered ('{got.Code}', '{got.Message}')");
        var leftover = await PolicyText(sqs, url);
        Ensure(leftover is null, $"the refused grant left a Policy attribute: '{leftover}'");

        await sqs.AddPermissionAsync(new AddPermissionRequest
        {
            QueueUrl = url, Label = "RootArnReceive", AWSAccountIds = [ctx.Account], Actions = ["ReceiveMessage"],
        });
        var text = await PolicyText(sqs, url);
        Ensure(text is not null, "the grant to the bare account number wrote no Policy attribute");
        using var doc = JsonDocument.Parse(text);
        var statements = doc.RootElement.GetProperty("Statement").EnumerateArray().ToList();
        Ensure(statements.Count == 1, $"expected one statement, got {statements.Count}");
        var stmt = statements[0];
        var sid = stmt.GetProperty("Sid").GetString();
        var principal = stmt.GetProperty("Principal");
        var principalIsRoot = principal.ValueKind == JsonValueKind.Object
            && principal.EnumerateObject().Count() == 1
            && principal.TryGetProperty("AWS", out var aws)
            && aws.ValueKind == JsonValueKind.String
            && aws.GetString() == rootArn;
        Ensure(sid == "RootArnReceive" && principalIsRoot,
            $"the granted statement is Sid='{sid}'; its principal is the account root: {(principalIsRoot ? "True" : "False")}");
    }

    /// <summary>The queue's Policy attribute, or null while the queue has none.</summary>
    private static async Task<string?> PolicyText(AmazonSQSClient sqs, string url) =>
        (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["Policy"] }))
            .Attributes?.GetValueOrDefault("Policy");

    /// <summary>(code, message) of the error fn raises; an unexpected success raises too.</summary>
    private static async Task<(string? Code, string? Message)> Refusal<T>(Func<Task<T>> fn)
        where T : class
    {
        var (result, error) = await FidelityContext.Capture(fn);
        if (error is not null)
        {
            return (error.Code, error.Message);
        }

        throw Fail($"expected the call to be refused, but it succeeded: {result}");
    }
}
