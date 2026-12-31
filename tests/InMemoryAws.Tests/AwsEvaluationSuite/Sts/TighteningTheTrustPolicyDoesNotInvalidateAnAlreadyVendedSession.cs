// Translated from behavioral/sts/check_tightening_the_trust_policy_does_not_invalidate_an_already_vended_session.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3.Model;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.tightening-the-trust-policy-does-not-invalidate-an-already-vended-session</summary>
[Category("AwsEvaluationSuite")]
public sealed class TighteningTheTrustPolicyDoesNotInvalidateAnAlreadyVendedSession
{
    // AWS caches an ALLOW decision for a (role, caller) pair for ~5 minutes: after a trust policy is
    // tightened, AssumeRole keeps succeeding for ~300s even though GetRole returns the new document.
    private const double CacheDeadlineS = 600.0;
    private const double DocumentDeadlineS = 60.0;
    private const int FreezeReads = 3;
    // What _error_code returns when the call succeeds; equal to no AWS error code.
    private const string Succeeded = "<call succeeded>";

    /// <summary>
    /// Tightening a role's trust policy makes AssumeRole fail with AccessDenied and the exact message,
    /// while a session vended before the edit keeps the same identity and still reads its S3 object.
    /// Reference: https://docs.aws.amazon.com/IAM/latest/UserGuide/id_roles_use_revoke-sessions.html
    /// </summary>
    [Test]
    [DisplayName("sts.tightening-the-trust-policy-does-not-invalidate-an-already-vended-session")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.RealTimeBudgetMilliseconds, cancellationToken);
        var sts = ctx.Sts;
        var iam = ctx.Iam;
        var s3 = ctx.S3;

        async Task<string> ErrorCode(Func<Task> fn)
        {
            try
            {
                await fn();
            }
            catch (AmazonServiceException exc)
            {
                return BotoCode(exc);
            }

            return Succeeded;
        }

        // Bounded poll to a condition; raises on deadline miss.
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

        async Task<string> PollAllowed<T>(Func<Task<T>> fn, double timeoutS = 240.0, string what = "call")
        {
            return await Poll(() => ErrorCode(fn), c => c == Succeeded, timeoutS, intervalS: 3.0, description: $"{what} became permitted");
        }

        List<IamTag> TagsKv(string scenario)
        {
            return [new IamTag { Key = "sim2real:managed", Value = "true" }, new IamTag { Key = "sim2real", Value = scenario }];
        }

        var account = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        JsonNode? Trust(JsonNode? principalArn, JsonNode? condition = null)
        {
            JsonNode? stmt = new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = principalArn?.DeepClone() },
                ["Action"] = new JsonArray((JsonNode?)"sts:AssumeRole"),
            };

            if (condition is not null)
            {
                stmt!["Condition"] = condition?.DeepClone();
            }

            return new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray((JsonNode?)stmt?.DeepClone()) };
        }

        async Task DropRole(string roleName)
        {
            await foreach (var page in iam.Paginators.ListRolePolicies(new ListRolePoliciesRequest { RoleName = roleName }).Responses)
            {
                foreach (var pname in (page.PolicyNames ?? []))
                {
                    await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = pname });
                }
            }

            await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
            await Poll(
                () => ErrorCode(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })),
                c => c == "NoSuchEntity",
                timeoutS: 90.0,
                intervalS: 2.0,
                description: $"role {roleName} disappeared");
        }

        async Task DropBucket(string bucket)
        {
            await foreach (var page in s3.Paginators.ListObjectsV2(new ListObjectsV2Request { BucketName = bucket }).Responses)
            {
                foreach (var obj in (page.S3Objects ?? []))
                {
                    await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = obj.Key });
                }
            }

            await s3.DeleteBucketAsync(new DeleteBucketRequest { BucketName = bucket });
            await Poll(
                () => ErrorCode(() => s3.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket })),
                code => code is "404" or "NoSuchBucket",
                timeoutS: 90.0,
                intervalS: 2.0,
                description: $"bucket {bucket} disappeared");
        }

        async Task<string> NewBucket(string scenario)
        {
            var bucket = FidelityContext.UniqueName("sim2real-behav-sts-");
            var paramsValue = new PutBucketRequest { BucketName = bucket };

            if (!string.IsNullOrEmpty(ctx.Region) && ctx.Region != "us-east-1")
            {
                paramsValue.BucketRegionName = ctx.Region;
            }

            await s3.PutBucketAsync(paramsValue);
            ctx.OnCleanup(() => DropBucket(bucket));
            await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = S3Tags(TagsKv(scenario)) });
            return bucket;
        }

        var refusal = new Dictionary<string, string>();

        // The AssumeRole response on success, or the error code string on failure (its message kept in `refusal`).
        async Task<object?> TryAssume(AmazonSecurityTokenServiceClient client, string roleArn, string sessionName)
        {
            try
            {
                return await client.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = sessionName });
            }
            catch (AmazonServiceException exc)
            {
                refusal["message"] = exc.Message;
                return BotoCode(exc);
            }
        }

        async Task<object?> WaitAssumable(AmazonSecurityTokenServiceClient client, string roleArn, string sessionName)
        {
            return await Poll(
                () => TryAssume(client, roleArn, sessionName),
                r => r is AssumeRoleResponse,
                timeoutS: 240.0,
                intervalS: 3.0,
                description: $"role {roleArn} became assumable");
        }

        async Task WaitCredsActive(Credentials creds)
        {
            var probe = ctx.StsClient(credentials: creds);
            await Poll(
                () => ErrorCode(() => probe.GetCallerIdentityAsync(new GetCallerIdentityRequest())),
                c => c == Succeeded,
                timeoutS: 180.0,
                intervalS: 2.0,
                description: "temporary credentials became active");
        }

        var scenario = "sts-trust-tighten-spares-live-session";
        var bucket = await NewBucket(scenario);
        var key = "live-session-survives";
        var payload = "a-trust-policy-is-an-assumption-time-gate"u8.ToArray();
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(payload) });
        var objectArn = $"arn:aws:s3:::{bucket}/{key}";

        var roleName = FidelityContext.UniqueName("sim2real-behav-tighten-");
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(Trust($"arn:aws:iam::{account}:root")),
            MaxSessionDuration = 3600,
            Tags = TagsKv(scenario),
        })).Role.Arn;
        ctx.OnCleanup(() => DropRole(roleName));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = "read-the-object",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:GetObject", ["Resource"] = objectArn }),
            }),
        });

        var sessionName = FidelityContext.UniqueName("sim2real-behav-sess-");
        var creds = ((AssumeRoleResponse)(await WaitAssumable(sts, roleArn, sessionName))!).Credentials;
        await WaitCredsActive(creds);
        var sessS3 = ctx.S3Client(credentials: creds);
        var sessSts = ctx.StsClient(credentials: creds);

        async Task<byte[]> Read()
        {
            return await S3Fidelity.GetBytes(sessS3, bucket, key);
        }

        await PollAllowed(
            () => sessS3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key }),
            what: "the vended session's GetObject before the tightening");
        var beforeBytes = await Read();
        Ensure(
            Py.Equal(beforeBytes, payload),
            $"positive control read wrong bytes from s3://{bucket}/{key}: expected {Py.Repr(payload)}, got {Py.Repr(beforeBytes)}");
        var sessionArn = (await sessSts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        Ensure(
            sessionArn.StartsWith($"arn:aws:sts::{account}:assumed-role/{roleName}/", StringComparison.Ordinal),
            $"the vended session does not present as a session of {roleName}: got {Py.Repr(sessionArn)}");

        // IAM refuses a Principal naming a nonexistent entity ("Invalid principal in policy"), but a
        // Condition value is a plain string, so the unmatchable ARN goes in aws:PrincipalArn instead.
        var unmatchableArn = $"arn:aws:iam::{account}:user/{FidelityContext.UniqueName("sim2real-behav-nobody-")}";
        await iam.UpdateAssumeRolePolicyAsync(new UpdateAssumeRolePolicyRequest
        {
            RoleName = roleName,
            PolicyDocument = Dumps(Trust(
                $"arn:aws:iam::{account}:root",
                condition: new JsonObject { ["StringEquals"] = new JsonObject { ["aws:PrincipalArn"] = unmatchableArn } })),
        });

        var stored = await Poll(
            async () => Document((await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role.AssumeRolePolicyDocument),
            doc => Dumps(doc).IndexOf(unmatchableArn, StringComparison.Ordinal) != -1,
            DocumentDeadlineS,
            intervalS: 2.0,
            description: "GetRole reflected the tightened AssumeRolePolicyDocument");
        var storedConditions = stored!["Statement"]!.AsArray().Select(s => s?["Condition"]?["StringEquals"]?["aws:PrincipalArn"]).ToList();
        Ensure(
            Py.Equal(storedConditions, new List<JsonNode?> { unmatchableArn }),
            $"GetRole's stored trust policy names the wrong condition principal after the tightening: expected [{Py.Repr(unmatchableArn)}], got {Py.Repr(storedConditions)}");

        // The deadline outlasts the ~300s STS decision cache.
        var refused = await Poll(
            () => TryAssume(sts, roleArn, FidelityContext.UniqueName("sim2real-behav-sess-")),
            r => r is "AccessDenied",
            CacheDeadlineS,
            intervalS: 5.0,
            description: $"AssumeRole on {roleArn} began returning AccessDenied");
        Ensure(
            refused is "AccessDenied",
            $"expected AssumeRole to be refused with AccessDenied once the trust policy named only {unmatchableArn}, got {Py.Repr(refused)}");
        var callerArn = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        var deniedMessage = $"User: {callerArn} is not authorized to perform: sts:AssumeRole on resource: {roleArn}";
        Ensure(refusal["message"] == deniedMessage, $"expected message {Py.Repr(deniedMessage)}, got {Py.Repr(refusal["message"])}");

        // Several reads, so a lazy invalidation on a later call is caught too.
        foreach (var attempt in Enumerable.Range(0, FreezeReads))
        {
            var afterBytes = await Read();
            Ensure(
                Py.Equal(afterBytes, payload),
                $"read {attempt + 1} of {FreezeReads} by the already-vended session returned the wrong bytes from s3://{bucket}/{key} after the trust policy was tightened: expected {Py.Repr(payload)}, got {Py.Repr(afterBytes)} -- a trust policy governs ASSUMPTION, not the calls of a session that was already issued");
        }

        var afterArn = (await sessSts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        Ensure(
            afterArn == sessionArn,
            $"the already-vended session's identity changed after the trust policy was tightened: expected {Py.Repr(sessionArn)}, got {Py.Repr(afterArn)}");

        var stillRefused = await TryAssume(sts, roleArn, FidelityContext.UniqueName("sim2real-behav-sess-"));
        Ensure(
            stillRefused is "AccessDenied",
            $"AssumeRole stopped being refused again at the end of the check, so the two halves were not observed in the same state: expected AccessDenied, got {Py.Repr(stillRefused)}");
        Ensure(refusal["message"] == deniedMessage, $"expected message {Py.Repr(deniedMessage)}, got {Py.Repr(refusal["message"])}");
        var terminal = await Read();
        Ensure(
            Py.Equal(terminal, payload),
            $"the already-vended session could not read s3://{bucket}/{key} while AssumeRole on its own role was refused: expected {Py.Repr(payload)}, got {Py.Repr(terminal)}");
    }
}
