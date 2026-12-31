// Translated from behavioral/sts/check_get_access_key_info_names_the_account_of_a_key_set_inactive.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-access-key-info-names-the-account-of-a-key-set-inactive</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetAccessKeyInfoNamesTheAccountOfAKeySetInactive
{
    private const string Check = "get-access-key-info-names-the-account-of-a-key-set-inactive";

    // A key status change reaches request signing only after IAM propagates it.
    private const double KeyStateWaitS = 600.0;
    private static readonly (string, string) InvalidToken = ("InvalidClientTokenId", "The security token included in the request is invalid.");

    /// <summary>
    /// GetAccessKeyInfo names the owning account for an access key whether it is Active or Inactive, while
    /// the Inactive key itself is refused with InvalidClientTokenId. Reference:
    /// https://docs.aws.amazon.com/STS/latest/APIReference/API_GetAccessKeyInfo.html
    /// </summary>
    [Test]
    [DisplayName("sts.get-access-key-info-names-the-account-of-a-key-set-inactive")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;

        var user = FidelityContext.UniqueName("sim2real-keystate-");
        var userArn = (await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Tags = [new IamTag { Key = "sim2real", Value = Check }] })).User.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }), "NoSuchEntity"));
        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = user })).AccessKey;
        var keyId = key.AccessKeyId;
        ctx.OnCleanup(Teardown(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = user, AccessKeyId = keyId }), "NoSuchEntity"));
        Ensure(
            keyId.StartsWith("AKIA", StringComparison.Ordinal) && keyId.Length == 20,
            $"a long-term access key id of length {keyId.Length} does not start with AKIA");
        var asKey = KeyClient(ctx, keyId, key.SecretAccessKey);

        // Positive control: the Active key signs a request as its user.
        var me = (GetCallerIdentityResponse)await AwaitKeyState(ctx, () => asKey.GetCallerIdentityAsync(new GetCallerIdentityRequest()), usable: true);
        Ensure(me.Arn == userArn, $"the active key acts as an ARN of length {me.Arn.Length}");
        var whileActive = (await sts.GetAccessKeyInfoAsync(new GetAccessKeyInfoRequest { AccessKeyId = keyId })).Account;
        Ensure(whileActive == ctx.Account, $"GetAccessKeyInfo of the active key named {Py.Repr(whileActive)}");

        await iam.UpdateAccessKeyAsync(new UpdateAccessKeyRequest { UserName = user, AccessKeyId = keyId, Status = "Inactive" });
        var statuses = ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = user })).AccessKeyMetadata ?? []).ToDictionary(k => k.AccessKeyId, k => k.Status.Value);
        Ensure(
            Py.Equal(statuses, new Dictionary<string, string> { [keyId] = "Inactive" }),
            $"the user's keys read back as {Py.Repr(statuses.Values.Order(StringComparer.Ordinal).ToList())}");
        var refused = ((string, string))await AwaitKeyState(ctx, () => asKey.GetCallerIdentityAsync(new GetCallerIdentityRequest()), usable: false);
        Ensure(refused == InvalidToken, $"the inactive key's own request gave {Py.Repr(refused)}");

        // The key's state is not part of the answer: the inactive key still resolves to its account.
        var whileInactive = (await sts.GetAccessKeyInfoAsync(new GetAccessKeyInfoRequest { AccessKeyId = keyId })).Account;
        Ensure(whileInactive == ctx.Account, $"GetAccessKeyInfo of the inactive key named {Py.Repr(whileInactive)}");

        await iam.UpdateAccessKeyAsync(new UpdateAccessKeyRequest { UserName = user, AccessKeyId = keyId, Status = "Active" });
        var back = (GetCallerIdentityResponse)await AwaitKeyState(ctx, () => asKey.GetCallerIdentityAsync(new GetCallerIdentityRequest()), usable: true);
        Ensure(back.Arn == userArn, $"the reactivated key acts as an ARN of length {back.Arn.Length}");
        var after = (await sts.GetAccessKeyInfoAsync(new GetAccessKeyInfoRequest { AccessKeyId = keyId })).Account;
        Ensure(
            after == whileActive && whileActive == whileInactive,
            $"GetAccessKeyInfo answers differ across states: {Py.Repr(whileActive)}, {Py.Repr(whileInactive)}, {Py.Repr(after)}");
    }

    private static AmazonSecurityTokenServiceClient KeyClient(FidelityContext ctx, string keyId, string secret)
    {
        return ctx.StsClient(credentials: new BasicAWSCredentials(keyId, secret));
    }

    /// <summary>
    /// Call `call` until the key's new status shows: an answer when `usable`, else a refusal. Returns the
    /// answer, or the (code, message) of the refusal.
    /// </summary>
    private static async Task<object> AwaitKeyState(FidelityContext ctx, Func<Task<GetCallerIdentityResponse>> call, bool usable)
    {
        double? left = ctx.TimeLeftSeconds;
        left = left ?? 300.0;
        var start = FidelityTime.Monotonic();
        var deadline = start + Math.Max(10.0, Math.Min(KeyStateWaitS, left!.Value - 60));
        var pause = 1.0;

        while (true)
        {
            try
            {
                var answer = await call();

                if (usable)
                {
                    return answer;
                }
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;

                if (!usable)
                {
                    return (err.ErrorCode, err.Message);
                }

                if (err.ErrorCode != InvalidToken.Item1)
                {
                    throw;
                }
            }

            if (FidelityTime.Monotonic() > deadline)
            {
                throw Fail($"the key never became {(usable ? "usable" : "refused")} in {FidelityTime.Monotonic() - start:F0} s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 2.0);
        }
    }
}
