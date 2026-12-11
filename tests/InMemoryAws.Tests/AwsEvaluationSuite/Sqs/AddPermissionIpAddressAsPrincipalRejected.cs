// Translated from behavioral/sqs/check_add_permission_ip_address_as_principal_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.add-permission-ip-address-as-principal-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AddPermissionIpAddressAsPrincipalRejected
{
    private const string Check = "add-permission-ip-address-as-principal-rejected";
    private const string Address = "198.51.100.7";

    /// <summary>
    /// AddPermission grants only to account principals: an IP address in AWSAccountIds is refused
    /// and adds no statement, while the same grant to the queue owner's account succeeds.
    /// </summary>
    [Test]
    [DisplayName("sqs.add-permission-ip-address-as-principal-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-perm-addr-"),
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        await sqs.AddPermissionAsync(new AddPermissionRequest
        {
            QueueUrl = url, Label = "OwnAccountSend", AWSAccountIds = [ctx.Account], Actions = ["SendMessage"],
        });
        var sids = await Sids(sqs, url);
        Ensure(sids.SetEquals(["OwnAccountSend"]), $"the control grant left statements {Show(sids)}");

        var got = await Refusal(() => sqs.AddPermissionAsync(new AddPermissionRequest
        {
            QueueUrl = url, Label = "AddressSend", AWSAccountIds = [Address], Actions = ["SendMessage"],
        }));
        var want = $"Value [{Address}] for parameter PrincipalId is invalid. Reason: Unable to verify.";
        Ensure(got == ("InvalidParameterValue", want), $"AddPermission naming an IP address answered ('{got.Code}', '{got.Message}')");
        sids = await Sids(sqs, url);
        Ensure(sids.SetEquals(["OwnAccountSend"]), $"the refused grant changed the policy statements to {Show(sids)}");

        await sqs.AddPermissionAsync(new AddPermissionRequest
        {
            QueueUrl = url, Label = "AddressSend", AWSAccountIds = [ctx.Account], Actions = ["SendMessage"],
        });
        sids = await Sids(sqs, url);
        Ensure(sids.SetEquals(["OwnAccountSend", "AddressSend"]),
            $"the same label granted to the owner account left statements {Show(sids)}");
    }

    private static string Show(HashSet<string> sids) =>
        "[" + string.Join(", ", sids.Order(StringComparer.Ordinal).Select(s => $"'{s}'")) + "]";

    private static async Task<HashSet<string>> Sids(AmazonSQSClient sqs, string url)
    {
        var policy = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["Policy"] })).Attributes["Policy"];
        using var doc = JsonDocument.Parse(policy);
        return doc.RootElement.GetProperty("Statement").EnumerateArray().Select(s => s.GetProperty("Sid").GetString()!).ToHashSet();
    }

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
