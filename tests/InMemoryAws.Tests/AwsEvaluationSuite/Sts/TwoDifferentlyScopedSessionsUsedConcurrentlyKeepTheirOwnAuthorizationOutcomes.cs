// Translated from behavioral/sts/check_two_differently_scoped_sessions_used_concurrently_keep_their_own_authorization_outcomes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.two-differently-scoped-sessions-used-concurrently-keep-their-own-authorization-outcomes</summary>
[Category("AwsEvaluationSuite")]
public sealed class TwoDifferentlyScopedSessionsUsedConcurrentlyKeepTheirOwnAuthorizationOutcomes
{
    // What _error_code returns when the call succeeds: equal to no AWS error code.
    private const string Succeeded = "<call succeeded>";

    /// <summary>
    /// Two sessions of one role, scoped by session policy to ListBucket and GetObject, used concurrently
    /// for twenty rounds each keep exactly their own allow/deny outcome; no bleed-over. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/access_policies.html#policies_session
    /// </summary>
    [Test]
    [DisplayName("sts.two-differently-scoped-sessions-used-concurrently-keep-their-own-authorization-outcomes")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "S3 does not apply the caller's IAM policies: a session reads objects its session policy does not allow")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var sts = ctx.Sts;
        var iam = ctx.Iam;
        var s3 = ctx.S3;

        // The error CODE of a failing call, or `_SUCCEEDED` (equal to no AWS code) if it succeeded, so an unexpected
        // success never compares equal to an expected code.
        async Task<string> ErrorCode(Func<Task> fn)
        {
            try
            {
                await fn();
            }
            catch (AmazonServiceException exc)
            {
                return exc.ErrorCode;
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

        // Poll until fn() SUCCEEDS. IAM/STS propagation is per-replica: a replica that already holds a new key can still
        // lack its policy, so a single-shot success assertion after polling past InvalidClientTokenId is racy -- it can
        // pass and then transiently 403. Polling on the exact expected success is the only barrier that is not.
        async Task<string> PollAllowed<T>(Func<Task<T>> fn, double timeoutS = 240.0, string what = "call")
        {
            return await Poll(() => ErrorCode(fn), c => c == Succeeded, timeoutS, intervalS: 3.0, description: $"{what} became permitted");
        }

        // Poll until fn() fails with EXACTLY `expected`. Only ever called after a positive control on the same session
        // has proven the credential live, so a permissive implementation simply never reaches the condition and the
        // deadline miss IS the verdict.
        async Task<string> PollDenied<T>(Func<Task<T>> fn, string expected, double timeoutS = 180.0, string what = "call")
        {
            return await Poll(
                () => ErrorCode(fn),
                c => c == expected,
                timeoutS,
                intervalS: 3.0,
                description: $"{what} became refused with {expected}");
        }

        async Task WaitCredsActive(Credentials creds)
        {
            // GetCallerIdentity needs no permissions, so it is the one safe liveness probe for a
            // session whose permissions are deliberately narrow.
            var probe = ctx.StsClient(credentials: creds);
            await Poll(
                () => ErrorCode(() => probe.GetCallerIdentityAsync(new GetCallerIdentityRequest())),
                c => c == Succeeded,
                timeoutS: 180.0,
                intervalS: 2.0,
                description: "temporary credentials became active");
        }

        List<IamTag> TagsKv(string scenario)
        {
            return [new IamTag { Key = "sim2real:managed", Value = "true" }, new IamTag { Key = "sim2real", Value = scenario }];
        }

        var account = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        JsonNode? TrustRoot()
        {
            return new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{account}:root" },
                    ["Action"] = new JsonArray((JsonNode?)"sts:AssumeRole"),
                }),
            };
        }

        JsonNode? Allow(JsonNode? actions, string resource = "*")
        {
            return new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = actions?.DeepClone(), ["Resource"] = resource }),
            };
        }

        async Task DropRole(string roleName)
        {
            // Attached managed policies, inline policies AND a permissions boundary all block
            // delete_role, so all three come off first; then poll to actual disappearance.
            await foreach (var page in iam.Paginators.ListAttachedRolePolicies(new ListAttachedRolePoliciesRequest { RoleName = roleName }).Responses)
            {
                foreach (var pol in (page.AttachedPolicies ?? []))
                {
                    await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = roleName, PolicyArn = pol.PolicyArn });
                }
            }

            await foreach (var page in iam.Paginators.ListRolePolicies(new ListRolePoliciesRequest { RoleName = roleName }).Responses)
            {
                foreach (var pname in (page.PolicyNames ?? []))
                {
                    await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = pname });
                }
            }

            if ((await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role.PermissionsBoundary is not null)
            {
                await iam.DeleteRolePermissionsBoundaryAsync(new DeleteRolePermissionsBoundaryRequest { RoleName = roleName });
            }

            await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
            await Poll(
                () => ErrorCode(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })),
                c => c == "NoSuchEntity",
                timeoutS: 90.0,
                intervalS: 2.0,
                description: $"role {roleName} disappeared");
        }

        async Task DropBucket(string bucket, AmazonS3Client? client = null)
        {
            var c = client ?? s3;

            await foreach (var page in c.Paginators.ListObjectsV2(new ListObjectsV2Request { BucketName = bucket }).Responses)
            {
                foreach (var obj in (page.S3Objects ?? []))
                {
                    await c.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = obj.Key });
                }
            }

            await c.DeleteBucketAsync(new DeleteBucketRequest { BucketName = bucket });
            await Poll(
                () => ErrorCode(() => c.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket })),
                code => code is "404" or "NoSuchBucket",
                timeoutS: 90.0,
                intervalS: 2.0,
                description: $"bucket {bucket} disappeared");
        }

        async Task<string> NewBucket(string scenario, AmazonS3Client? client = null, string? region = null)
        {
            var c = client ?? s3;
            var bucket = FidelityContext.UniqueName("sim2real-behav-sts-");
            var paramsValue = new PutBucketRequest { BucketName = bucket };
            var targetRegion = region ?? ctx.Region;

            if (!string.IsNullOrEmpty(targetRegion) && targetRegion != "us-east-1")
            {
                paramsValue.BucketRegionName = targetRegion;
            }

            await c.PutBucketAsync(paramsValue);
            ctx.OnCleanup(() => DropBucket(bucket, c));
            await c.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = S3Tags(TagsKv(scenario)) });
            return bucket;
        }

        // The AssumeRole response on success, or the error CODE string on failure -- so `result == "AccessDenied"`
        // proves the code AND that no credentials were issued.
        async Task<object?> TryAssume(AmazonSecurityTokenServiceClient client, string roleArn, AssumeRoleRequest kw)
        {
            try
            {
                return await client.AssumeRoleAsync(
                    With(kw, r =>
                    {
                        r.RoleArn = roleArn;
                        r.RoleSessionName = FidelityContext.UniqueName("sim2real-behav-sess-");
                    }));
            }
            catch (AmazonServiceException exc)
            {
                return exc.ErrorCode;
            }
        }

        async Task<object?> WaitAssumable(AmazonSecurityTokenServiceClient client, string roleArn, AssumeRoleRequest kw)
        {
            // Trust-policy propagation is real: the first AssumeRole against a new role fails for
            // seconds. Establishing this positive control BEFORE any negative assertion is what keeps
            // a still-propagating grant from being read as a refusal.
            return await Poll(
                () => TryAssume(client, roleArn, kw),
                r => r is AssumeRoleResponse,
                timeoutS: 240.0,
                intervalS: 3.0,
                description: $"role {roleArn} became assumable");
        }

        // Transient conditions that are NOT authorization decisions. Retried, never recorded as an
        // outcome -- an emulator that throttles is not an emulator that denied.
        var transient = new HashSet<string>
        {
            "SlowDown",
            "503",
            "ServiceUnavailable",
            "InternalError",
            "RequestTimeout",
            "Throttling",
            "ThrottlingException",
            "RequestLimitExceeded",
        };

        // "True" on success, else the exact error code. Retries only transient conditions.
        async Task<string> Outcome(Func<Task> fn, int attempts = 6)
        {
            foreach (var i in Enumerable.Range(0, attempts))
            {
                try
                {
                    await fn();
                    return "True";
                }
                catch (AmazonServiceException exc)
                {
                    var code = exc.ErrorCode;

                    if (transient.Contains(code) && i < attempts - 1)
                    {
                        await FidelityTime.Delay(TimeSpan.FromSeconds(1.0 + i));
                        continue;
                    }

                    return code;
                }
            }

            throw Fail("unreachable");
        }

        var scenario = "sts-concurrent-scoped-sessions";
        var bucket = await NewBucket(scenario);
        var payload = "concurrent"u8.ToArray();
        var key = "concurrent-scoped-object";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(payload) });

        var bucketArn = $"arn:aws:s3:::{bucket}";
        var objectsArn = $"arn:aws:s3:::{bucket}/*";

        var roleName = FidelityContext.UniqueName("sim2real-behav-sts-role-");
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(TrustRoot()),
            MaxSessionDuration = 3600,
            Tags = TagsKv(scenario),
        })).Role.Arn;
        ctx.OnCleanup(() => DropRole(roleName));
        // The ROLE allows both operations, so neither denial below can come from the role.
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = "sim2real-behav-inline",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    new JsonObject { ["Effect"] = "Allow", ["Action"] = new JsonArray((JsonNode?)"s3:ListBucket"), ["Resource"] = bucketArn },
                    new JsonObject { ["Effect"] = "Allow", ["Action"] = new JsonArray((JsonNode?)"s3:GetObject"), ["Resource"] = objectsArn }),
            }),
        });

        var listOnly = await WaitAssumable(
            sts,
            roleArn,
            new AssumeRoleRequest { Policy = Dumps(Allow(new JsonArray((JsonNode?)"s3:ListBucket"), bucketArn)) });
        var getOnly = await WaitAssumable(
            sts,
            roleArn,
            new AssumeRoleRequest { Policy = Dumps(Allow(new JsonArray((JsonNode?)"s3:GetObject"), objectsArn)) });

        await WaitCredsActive(((AssumeRoleResponse)listOnly!).Credentials);
        await WaitCredsActive(((AssumeRoleResponse)getOnly!).Credentials);
        // Both clients are built BEFORE any thread starts, so the run measures the two sessions rather
        // than a race in client construction.
        var listS3 = ctx.S3Client(credentials: ((AssumeRoleResponse)listOnly!).Credentials);
        var getS3 = ctx.S3Client(credentials: ((AssumeRoleResponse)getOnly!).Credentials);
        var listSts = ctx.StsClient(credentials: ((AssumeRoleResponse)listOnly!).Credentials);
        var getSts = ctx.StsClient(credentials: ((AssumeRoleResponse)getOnly!).Credentials);

        // --- Both sessions really are distinct sessions of the same role, established before the
        // concurrent phase so a failure here is not attributed to contention.
        var listIdent = await listSts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        var getIdent = await getSts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(
            listIdent.UserId != getIdent.UserId,
            $"the two sessions share a UserId, so they are not distinct sessions and the invariant below would be vacuous: {Py.Repr(listIdent.UserId)}");
        Ensure(
            Py.RSplit(listIdent.Arn, "/", 1)[0] == Py.RSplit(getIdent.Arn, "/", 1)[0],
            $"the two sessions must come from the SAME role, or a differing outcome is explained by a differing role rather than by the session policy: {Py.Repr(listIdent.Arn)} vs {Py.Repr(getIdent.Arn)}");

        // --- PROPAGATION BARRIER: each session's permitted operation must work before any denial is
        // read as a denial. This is the bounded poll on the exact expected success, not a single shot:
        // STS/IAM propagation is per-replica, so a one-shot success can be followed by a transient 403.
        await PollAllowed(
            () => listS3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, MaxKeys = 1 }),
            what: "LIST-scoped session performing its permitted ListBucket");
        await PollAllowed(
            () => getS3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key }),
            what: "GET-scoped session performing its permitted GetObject");
        await PollDenied(
            () => listS3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key }),
            "AccessDenied",
            what: "LIST-scoped session attempting GetObject");
        await PollDenied(
            () => getS3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, MaxKeys = 1 }),
            "AccessDenied",
            what: "GET-scoped session attempting ListBucket");

        var roundsN = 20;

        // One round: BOTH sessions attempt BOTH operations. Four outcomes.
        async Task<JsonNode> Round(int i)
        {
            return new JsonObject
            {
                ["round"] = i,
                ["list_by_list"] = await Outcome(() => listS3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, MaxKeys = 1 })),
                ["get_by_list"] = await Outcome(() => listS3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key })),
                ["list_by_get"] = await Outcome(() => getS3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, MaxKeys = 1 })),
                ["get_by_get"] = await Outcome(() => getS3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key })),
            };
        }

        // Two workers share the rounds, as the pool of two threads does.
        var rounds = new JsonNode[roundsN];
        var next = 0;

        async Task Worker()
        {
            while (next < roundsN)
            {
                var i = next++;
                rounds[i] = await Round(i);
            }
        }

        using (ctx.Concurrently())
        {
            await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => FidelityTime.Run(Worker)));
        }

        Ensure(rounds.Count(r => r is not null) == roundsN, $"only {rounds.Count(r => r is not null)} of {roundsN} rounds completed, so the invariant is under-sampled");

        var badListByList = rounds.Where(r => (string?)r["list_by_list"] != "True").ToList();
        Ensure(
            badListByList.Count == 0,
            $"the LIST-scoped session failed a PERMITTED ListBucket in {badListByList.Count} of {roundsN} rounds: {Py.Repr(badListByList.Take(3).ToList())}");

        var badGetByList = rounds.Where(r => (string?)r["get_by_list"] != "AccessDenied").ToList();
        Ensure(
            badGetByList.Count == 0,
            $"the LIST-scoped session performed, or was refused for the wrong reason, a GetObject its session policy excludes, in {badGetByList.Count} of {roundsN} rounds: {Py.Repr(badGetByList.Take(3).ToList())}");

        var badGetByGet = rounds.Where(r => (string?)r["get_by_get"] != "True").ToList();
        Ensure(
            badGetByGet.Count == 0,
            $"the GET-scoped session failed a PERMITTED GetObject in {badGetByGet.Count} of {roundsN} rounds: {Py.Repr(badGetByGet.Take(3).ToList())}");

        var badListByGet = rounds.Where(r => (string?)r["list_by_get"] != "AccessDenied").ToList();
        Ensure(
            badListByGet.Count == 0,
            $"the GET-scoped session performed, or was refused for the wrong reason, a ListBucket its session policy excludes, in {badListByGet.Count} of {roundsN} rounds: {Py.Repr(badListByGet.Take(3).ToList())}");

        // --- The bytes were really moving: the GET-scoped session's reads returned the payload, so
        // "success" above was a real data-plane round trip and not a 200 with an empty body.
        var finalBody = await S3Fidelity.GetBytes(getS3, bucket, key);
        Ensure(
            Py.Equal(finalBody, payload),
            $"after twenty concurrent rounds the GET-scoped session must still read the object's real bytes; got {Py.Repr(finalBody)} instead of {Py.Repr(payload)}");
    }
}
