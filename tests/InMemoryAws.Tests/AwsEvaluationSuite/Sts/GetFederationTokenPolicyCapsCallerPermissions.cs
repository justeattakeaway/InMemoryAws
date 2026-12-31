// Translated from behavioral/sts/check_get_federation_token_policy_caps_caller_permissions.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
#pragma warning disable CS0618 // The check reads PackedPolicySize, which the SDK marks obsolete.
using System.Text.Json.Nodes;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-federation-token-policy-caps-caller-permissions</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetFederationTokenPolicyCapsCallerPermissions
{
    // : What ``_error`` returns for a call that succeeds: a code no AWS error can carry.
    private static readonly (string, string?) Succeeded = ("<call succeeded>", null);

    /// <summary>
    /// GetFederationToken's Policy caps the federated session: GetBucketLocation on an existing,
    /// caller-owned bucket is AccessDenied under a narrow policy and succeeds under a broad one, while a
    /// nonexistent bucket returns NoSuchBucket to both.
    /// </summary>
    [Test]
    [DisplayName("sts.get-federation-token-policy-caps-caller-permissions")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "S3 does not apply the caller's IAM policies: a federated session calls operations its session policy does not allow")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var sts = ctx.Sts;

        // fn()'s error (code, message), or `_SUCCEEDED` (a code no error can carry).
        async Task<(string, string?)> Error(Func<Task> fn)
        {
            try
            {
                await fn();
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;
                return (err.ErrorCode, err.Message);
            }

            return Succeeded;
        }

        // Bounded poll to a condition. Raises on deadline miss -- never a bare sleep.
        async Task<T> Poll<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS, double intervalS = 3.0, string description = "condition")
        {
            var deadline = FidelityTime.Monotonic() + timeoutS;

            while (true)
            {
                var last = await probe();

                if (predicate(last))
                {
                    return last;
                }

                if (FidelityTime.Monotonic() >= deadline)
                {
                    throw Fail($"{description} not reached within {timeoutS}s (last observed: {Py.Repr(last)})");
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        // Poll until fn() succeeds. Used for POSITIVE controls, where a transient InvalidClientTokenId or an
        // unpropagated identity policy must not be read as a denial.
        async Task<(string, string?)> PollAllowed<T>(Func<Task<T>> fn, double timeoutS = 120.0, string what = "call")
        {
            return await Poll(() => Error(fn), e => e == Succeeded, timeoutS, intervalS: 3.0, description: $"{what} became permitted");
        }

        // Poll until fn() fails with exactly `expected`. Called only after a positive control proved the credential
        // live, so a deadline miss is the verdict.
        async Task<(string, string?)> PollDenied<T>(Func<Task<T>> fn, string expected, double timeoutS = 60.0, string what = "call")
        {
            return await Poll(
                () => Error(fn),
                e => e.Item1 == expected,
                timeoutS,
                intervalS: 3.0,
                description: $"{what} became refused with {expected}");
        }

        async Task WaitCredsActive(Credentials creds)
        {
            // GetCallerIdentity requires no permissions, so it is the one safe liveness probe for a
            // session whose permissions are deliberately narrow.
            var probe = ctx.StsClient(credentials: creds);
            await Poll(
                () => Error(() => probe.GetCallerIdentityAsync(new GetCallerIdentityRequest())),
                e => e == Succeeded,
                timeoutS: 120.0,
                intervalS: 2.0,
                description: "temporary credentials became active");
        }

        GetCallerIdentityResponse? identityCache = null;

        async Task<GetCallerIdentityResponse?> Identity()
        {
            if (identityCache is null)
            {
                identityCache = await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
            }

            return identityCache;
        }

        async Task<string> AccountId()
        {
            return (await Identity())!.Account;
        }

        JsonNode? Allow(JsonNode? actions, string resource = "*", JsonNode? condition = null)
        {
            JsonNode? stmt = new JsonObject { ["Effect"] = "Allow", ["Action"] = actions?.DeepClone(), ["Resource"] = resource };

            if (condition is not null)
            {
                stmt!["Condition"] = condition?.DeepClone();
            }

            return new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray((JsonNode?)stmt?.DeepClone()) };
        }

        async Task DropBucket(AmazonS3Client s3Client, string bucket)
        {
            await foreach (var page in s3Client.Paginators.ListObjectsV2(new ListObjectsV2Request { BucketName = bucket }).Responses)
            {
                foreach (var obj in (page.S3Objects ?? []))
                {
                    await s3Client.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = obj.Key });
                }
            }

            await s3Client.DeleteBucketAsync(new DeleteBucketRequest { BucketName = bucket });
            await Poll(
                () => Error(() => s3Client.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket })),
                e => e.Item1 is "404" or "NoSuchBucket",
                timeoutS: 60.0,
                intervalS: 2.0,
                description: $"bucket {bucket} disappeared");
        }

        // An empty bucket, so the authorization decision is reached: S3 resolves the bucket name before authorizing, and
        // a nonexistent bucket is NoSuchBucket for any session.
        async Task<string> NewBucket(AmazonS3Client s3Client)
        {
            var bucket = FidelityContext.UniqueName("sim2real-behav-fedtgt-");
            var paramsValue = new PutBucketRequest { BucketName = bucket };
            // us-east-1 is S3's implicit default: CreateBucket rejects an explicit
            // LocationConstraint of "us-east-1" itself, so the param is omitted only there.
            if (!string.IsNullOrEmpty(ctx.Region) && ctx.Region != "us-east-1")
            {
                paramsValue.BucketRegionName = ctx.Region;
            }

            await s3Client.PutBucketAsync(paramsValue);
            ctx.OnCleanup(() => DropBucket(s3Client, bucket));
            return bucket;
        }

        var account = await AccountId();
        var ownerS3 = ctx.S3;
        var targetBucket = await NewBucket(ownerS3);
        var absentBucket = FidelityContext.UniqueName("sim2real-behav-absent-");
        var fedName = FidelityContext.UniqueName("sim2real-behav-fed-");

        string DeniedMessage(string action)
        {
            return $"User: arn:aws:sts::{account}:federated-user/{fedName} is not authorized to perform: {Py.Str(action)} on resource: \"arn:aws:s3:::{targetBucket}\" because no session policy allows the {Py.Str(action)} action";
        }

        // GetFederationToken creates no resource; the federated session simply expires.
        var narrow = await sts.GetFederationTokenAsync(new GetFederationTokenRequest
        {
            Name = fedName,
            Policy = Dumps(Allow(new JsonArray((JsonNode?)"s3:ListAllMyBuckets"))),
            DurationSeconds = 900,
        });

        var fedUser = narrow.FederatedUser;
        Ensure(
            fedUser.Arn == $"arn:aws:sts::{account}:federated-user/{fedName}",
            $"GetFederationToken.FederatedUser.Arn must have the sts federated-user form; got {Py.Repr(fedUser.Arn)}");
        var packed = narrow.PackedPolicySize;
        Ensure(
            packed is not null && 1 <= packed && packed <= 100,
            $"GetFederationToken must report PackedPolicySize as a 1..100 percentage whenever a Policy is supplied; got {Py.Repr(packed)} -- a missing value means the policy was never packed");
        Ensure(
            narrow.Credentials.AccessKeyId.StartsWith("ASIA", StringComparison.Ordinal),
            $"a federation token's access key id must be in the ASIA class; got prefix {Py.Repr(Py.Head(narrow.Credentials.AccessKeyId, 4))}");

        await WaitCredsActive(narrow.Credentials);
        var narrowS3 = ctx.S3Client(credentials: narrow.Credentials);

        // --- POSITIVE CONTROL: the one action the policy allows must work.
        await PollAllowed(
            () => narrowS3.ListBucketsAsync(new ListBucketsRequest()),
            what: "federated session s3:ListAllMyBuckets allowed by the supplied Policy");

        // --- Break exactly one thing: an s3 action the policy does NOT allow, on a bucket that
        // DOES exist and that the caller owns, so the authorization decision is actually reached.
        var denied = await PollDenied(
            () => narrowS3.GetBucketLocationAsync(new GetBucketLocationRequest { BucketName = targetBucket }),
            "AccessDenied",
            what: "federated session s3:GetBucketLocation excluded by the supplied Policy");
        Ensure(
            denied.Item1 == "AccessDenied",
            $"GetFederationToken's Policy must cap the federated session: GetBucketLocation on {targetBucket} returned {Py.Repr(denied)} instead of AccessDenied. The caller that minted this token owns that bucket, so anything other than AccessDenied means the Policy was ignored entirely");
        Ensure(denied.Item2 == DeniedMessage("s3:GetBucketLocation"), denied.Item2 ?? "");
        // A second excluded action, to prove the cap is the policy's action list and not a
        // GetBucketLocation special case.
        var deniedTagging = await PollDenied(
            () => narrowS3.GetBucketTaggingAsync(new GetBucketTaggingRequest { BucketName = targetBucket }),
            "AccessDenied",
            what: "federated session s3:GetBucketTagging excluded by the supplied Policy");
        Ensure(
            deniedTagging.Item1 == "AccessDenied",
            $"GetFederationToken's Policy must cap the federated session for a second, distinct action: s3:GetBucketTagging on {targetBucket} returned {Py.Repr(deniedTagging)} instead of AccessDenied, so the cap is not the policy's action list");
        Ensure(deniedTagging.Item2 == DeniedMessage("s3:GetBucketTagging"), deniedTagging.Item2 ?? "");

        // --- Widen ONLY the policy on a second token and the same call must now SUCCEED and return
        // the bucket's real location, proving the AccessDenied above came from the policy and not
        // from the caller lacking s3 permissions or the bucket being unreachable.
        var broad = await sts.GetFederationTokenAsync(new GetFederationTokenRequest
        {
            Name = FidelityContext.UniqueName("sim2real-behav-fed-"),
            Policy = Dumps(Allow(new JsonArray((JsonNode?)"s3:*"))),
            DurationSeconds = 900,
        });
        await WaitCredsActive(broad.Credentials);
        var broadS3 = ctx.S3Client(credentials: broad.Credentials);
        await PollAllowed(
            () => broadS3.GetBucketLocationAsync(new GetBucketLocationRequest { BucketName = targetBucket }),
            what: "federated session s3:GetBucketLocation permitted by a broad Policy");
        var located = await broadS3.GetBucketLocationAsync(new GetBucketLocationRequest { BucketName = targetBucket });
        Ensure(
            located.Location?.Value == ctx.Region,
            $"control leg failed: with a Policy allowing s3:* the same GetBucketLocation must succeed and report the bucket's region {Py.Repr(ctx.Region)}; got {Py.Repr(located)}");

        // --- The bucket NAME is resolved before any authorization decision: against a bucket that
        // exists nowhere, BOTH sessions get NoSuchBucket -- the narrow one never even reaches the
        // policy. This is why the discriminating call above has to target a real bucket.
        var narrowAbsent = await Error(() => narrowS3.GetBucketLocationAsync(new GetBucketLocationRequest { BucketName = absentBucket }));
        var broadAbsent = await Error(() => broadS3.GetBucketLocationAsync(new GetBucketLocationRequest { BucketName = absentBucket }));
        Ensure(
            narrowAbsent == ("NoSuchBucket", "The specified bucket does not exist"),
            $"S3 must resolve a nonexistent bucket name before authorizing, so even the capped session sees NoSuchBucket for {absentBucket}; got {Py.Repr(narrowAbsent)}");
        Ensure(
            broadAbsent == ("NoSuchBucket", "The specified bucket does not exist"),
            $"S3 must resolve a nonexistent bucket name before authorizing for the broad session too, so it should also see NoSuchBucket for {absentBucket}; got {Py.Repr(broadAbsent)}");

        // --- and the narrow session is still capped.
        var still = await PollDenied(
            () => narrowS3.GetBucketLocationAsync(new GetBucketLocationRequest { BucketName = targetBucket }),
            "AccessDenied",
            what: "narrow federated session (still capped)");
        Ensure(
            still == ("AccessDenied", DeniedMessage("s3:GetBucketLocation")),
            $"the narrow federated session must remain capped after the broad session's success proved the target reachable; got {Py.Repr(still)} instead of AccessDenied for {targetBucket}");
    }
}
