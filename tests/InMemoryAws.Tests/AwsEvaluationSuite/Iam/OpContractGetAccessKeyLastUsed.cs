// Translated from behavioral/iam/check_op_contract_get_access_key_last_used.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-getAccessKeyLastUsed</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractGetAccessKeyLastUsed
{
    private const string Check = "op-contract-getAccessKeyLastUsed";

    /// <summary>
    /// GetAccessKeyLastUsed resolves the owning UserName of an unused key with N/A ServiceName and Region,
    /// and refuses a well-formed never-issued AccessKeyId with AccessDenied and its exact message.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-getAccessKeyLastUsed")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var callerArn = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        var userName = FidelityContext.UniqueName("sim2real-behav-akl-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new IamTag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        var accessKeyId = key.AccessKeyId;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = accessKeyId }));

        var resp = await iam.GetAccessKeyLastUsedAsync(new GetAccessKeyLastUsedRequest { AccessKeyId = accessKeyId });
        Ensure(resp.UserName == userName, $"expected UserName {Py.Repr(userName)}, got {Py.Repr(resp.UserName)}");
        var lastUsed = resp.AccessKeyLastUsed;
        // A key that has never made a request has no ServiceName/Region -- AWS
        // reports the sentinel "N/A" for both rather than fabricating a value.
        Ensure((lastUsed.ServiceName ?? "N/A") == "N/A", "last_used.get('ServiceName', 'N/A') == 'N/A'");
        Ensure((lastUsed.Region ?? "N/A") == "N/A", "last_used.get('Region', 'N/A') == 'N/A'");

        // Well-formed (20 chars, satisfies the documented 16-128 char pattern) but
        // never issued by any account -- this must actually reach IAM rather than
        // being rejected client-side. IAM cannot resolve an owning user for an
        // unrecognized key and, rather than confirming its absence, refuses with
        // AccessDenied (not NoSuchEntity) so as not to leak whether the id exists.
        var neverIssued = "AKIA" + (new string('Z', 16));
        var (code, message) = await Error(() => iam.GetAccessKeyLastUsedAsync(new GetAccessKeyLastUsedRequest { AccessKeyId = neverIssued }));
        Ensure(code == "AccessDenied", $"expected AccessDenied, got {code}");
        var expected = $"User: {callerArn} is not authorized to perform iam:GetAccessKeyLastUsed on resource: access key {neverIssued}";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    /// <summary>
    /// Call fn(); return its error (Code, Message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected this call to be rejected, but it SUCCEEDED and returned {Py.Repr(result)}");
}
