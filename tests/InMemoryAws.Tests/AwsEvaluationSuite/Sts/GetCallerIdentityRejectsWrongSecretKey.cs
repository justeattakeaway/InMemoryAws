// Translated from behavioral/sts/check_get_caller_identity_rejects_wrong_secret_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-caller-identity-rejects-wrong-secret-key</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetCallerIdentityRejectsWrongSecretKey
{
    private const string ManagedTagKey = "sim2real:managed";

    private const string SignatureMismatchMessage = "The request signature we calculated does not match the signature you provided. Check your AWS Secret Access Key and signing method. Consult the service documentation for details.";

    /// <summary>
    /// A real access key id paired with a wrong secret fails SignatureDoesNotMatch with the exact message,
    /// so the refusal comes from SigV4 signature verification, not an unknown key.
    /// </summary>
    [Test]
    [DisplayName("sts.get-caller-identity-rejects-wrong-secret-key")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var (userName, userArn, userCreds) = await CreateUser(ctx, iam);
        JsonNode? tampered = new JsonObject
        {
            ["AccessKeyId"] = userCreds!["AccessKeyId"]!.GetValue<string>(),
            ["SecretAccessKey"] = BogusLongTermCreds()["SecretAccessKey"],
        };

        var tamperedSts = ctx.StsClient(credentials: SigningCredentials(tampered!));
        var (code, message) = await Error(() => tamperedSts.GetCallerIdentityAsync(new GetCallerIdentityRequest()));
        Ensure(
            code == "SignatureDoesNotMatch",
            $"expected SignatureDoesNotMatch for a real access key id paired with a wrong secret, got {Py.Repr(code)}");
        Ensure(message == SignatureMismatchMessage, message);
    }

    /// <summary>
    /// The (code, message) of the ClientError fn() raises; an unexpected success raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"real AWS rejects this signature with SignatureDoesNotMatch, but it SUCCEEDED and returned {Py.Repr(result)}");

    private static async Task<T> PollUntil<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS, double intervalS, string description)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        T last = default!;

        while (true)
        {
            last = await probe();

            if (predicate(last))
            {
                return last;
            }

            if (FidelityTime.Monotonic() >= deadline)
            {
                throw Fail($"{description} not reached within {timeoutS}s; last observed: {Py.Repr(last)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }
    }

    /// <summary>
    /// Block until a new access key authenticates; it is eventually consistent and can fail with
    /// InvalidClientTokenId / SignatureDoesNotMatch until it propagates.
    /// </summary>
    private static async Task<JsonNode?> WaitForCreds(FidelityContext ctx, JsonNode? creds)
    {
        var probeClient = ctx.StsClient(credentials: SigningCredentials(creds!));

        async Task<bool?> Probe()
        {
            try
            {
                await probeClient.GetCallerIdentityAsync(new GetCallerIdentityRequest());
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        await PollUntil(Probe, ok => ok == true, timeoutS: 60, intervalS: 2, description: "new access key becomes usable");
        return creds;
    }

    /// <summary>
    /// Full IAM user teardown: keys and inline policies must go before the user itself.
    /// </summary>
    private static async Task DeleteUser(AmazonIdentityManagementServiceClient iam, string name)
    {
        foreach (var key in ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = name })).AccessKeyMetadata ?? []))
        {
            try
            {
                await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = name, AccessKeyId = key.AccessKeyId });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        foreach (var policy in ((await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = name })).PolicyNames ?? []))
        {
            try
            {
                await iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = name, PolicyName = policy });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        await iam.DeleteUserAsync(new DeleteUserRequest { UserName = name });
    }

    /// <summary>
    /// Create an IAM user + access key, confirmed usable. Returns (user_name, user_arn, creds).
    /// </summary>
    private static async Task<(string, string, JsonNode?)> CreateUser(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, JsonNode? permissionsPolicy = null)
    {
        var name = FidelityContext.UniqueName("sim2real-behav-sts-user-");
        var resp = await iam.CreateUserAsync(new CreateUserRequest { UserName = name, Tags = [new IamTag { Key = ManagedTagKey, Value = "true" }] });
        ctx.OnCleanup(() => DeleteUser(iam, name));
        var arn = resp.User.Arn;

        if (permissionsPolicy is not null)
        {
            await iam.PutUserPolicyAsync(new PutUserPolicyRequest
            {
                UserName = name,
                PolicyName = "perm",
                PolicyDocument = Dumps(permissionsPolicy),
            });
        }

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = name })).AccessKey;
        JsonNode? creds = new JsonObject { ["AccessKeyId"] = key.AccessKeyId, ["SecretAccessKey"] = key.SecretAccessKey };
        await WaitForCreds(ctx, creds?.DeepClone());
        return (name, arn, creds);
    }

    /// <summary>
    /// Well-formed but entirely fictitious long-term credentials.
    /// </summary>
    private static Dictionary<string, string> BogusLongTermCreds()
    {
        var alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var body = string.Join("", (Guid.NewGuid().ToByteArray().Select(b => alphabet[b % alphabet.Length].ToString())));
        return new Dictionary<string, string>
        {
            ["AccessKeyId"] = "AKIA" + body,
            ["SecretAccessKey"] = Py.Head(Convert.ToBase64String([.. Guid.NewGuid().ToByteArray(), .. Guid.NewGuid().ToByteArray()]), 40),
        };
    }
}
