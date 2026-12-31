// Translated from behavioral/sts/check_get_access_key_info_round_trip_preserves_account_id.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-access-key-info-round-trip-preserves-account-id</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetAccessKeyInfoRoundTripPreservesAccountId
{
    /// <summary>
    /// The account id embedded in a freshly minted access key id is byte-identical to the account id
    /// GetAccessKeyInfo decodes back out of that same access key id.
    /// </summary>
    [Test]
    [DisplayName("sts.get-access-key-info-round-trip-preserves-account-id")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;

        var expectedAccount = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var userName = FidelityContext.UniqueName("sim2real-behav-gaki-");
        await iam.CreateUserAsync(new CreateUserRequest
        {
            UserName = userName,
            Tags = [new IamTag { Key = "sim2real:managed", Value = "true" }, new IamTag { Key = "sim2real:prefix", Value = "sim2real-behav" }],
        });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        var accessKey = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        var accessKeyId = accessKey.AccessKeyId;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = accessKeyId }));

        var resolved = await sts.GetAccessKeyInfoAsync(new GetAccessKeyInfoRequest { AccessKeyId = accessKeyId });
        Ensure(resolved.Account == expectedAccount, Py.Repr((resolved, expectedAccount)));
        // sanity: the field really is a plain decimal account id, not e.g. an ARN or UUID
        Ensure(resolved.Account.All(char.IsAsciiDigit) && resolved.Account.Length == 12, Py.Repr(resolved));
    }
}
