// Translated from behavioral/sts/check_role_chain_with_a_conflicting_source_identity_denied_and_the_matching_one_permitted.py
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

/// <summary>sts.role-chain-with-a-conflicting-source-identity-denied-and-the-matching-one-permitted</summary>
[Category("AwsEvaluationSuite")]
public sealed class RoleChainWithAConflictingSourceIdentityDeniedAndTheMatchingOnePermitted
{
    private const string MatchingIdentity = "sim2real-alice";
    private const string ConflictingIdentity = "sim2real-bob";
    // What _error_code returns when the call succeeds: equal to no AWS error code.
    private const string Succeeded = "<call succeeded>";

    /// <summary>
    /// SourceIdentity carries over a role chain and satisfies the next role's sts:SourceIdentity trust
    /// condition; changing it mid-chain is a ValidationError, a different value is AccessDenied, and
    /// chained sessions are capped at one hour. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/id_credentials_temp_control-access_monitor.html
    /// </summary>
    [Test]
    [DisplayName("sts.role-chain-with-a-conflicting-source-identity-denied-and-the-matching-one-permitted")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "S3 does not apply the caller's IAM policies: a role reads an object its policy does not grant")]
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

        // Poll until fn() SUCCEEDS. IAM/STS propagation is per-replica, so a replica can know a new key but not yet its
        // policy; only polling on the expected success is a safe barrier.
        async Task<string> PollAllowed<T>(Func<Task<T>> fn, double timeoutS = 240.0, string what = "call")
        {
            return await Poll(() => ErrorCode(fn), c => c == Succeeded, timeoutS, intervalS: 3.0, description: $"{what} became permitted");
        }

        // Poll until fn() fails with EXACTLY `expected`, returning (code, message). Only ever called after a positive
        // control on the same session has proven the credential live, so a permissive implementation simply never
        // reaches the condition and the deadline miss IS the verdict.
        async Task<(string, string)> PollDenied(Func<Task> fn, string expected, double timeoutS = 180.0, string what = "call")
        {
            var seen = new Dictionary<string, string>();

            async Task<string> Probe()
            {
                try
                {
                    await fn();
                }
                catch (AmazonServiceException exc)
                {
                    seen["message"] = exc.Message;
                    return exc.ErrorCode;
                }

                return Succeeded;
            }

            var code = await Poll(Probe, c => c == expected, timeoutS, intervalS: 3.0, description: $"{what} became refused with {expected}");
            return (code, seen.GetValueOrDefault("message", ""));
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

        // create_role, returning the Role dict or the error CODE. A just-created role ARN can be refused as a trust-
        // policy principal ("Invalid principal in policy") until IAM converges.
        async Task<object?> TryCreateRole(string roleName, JsonNode? trustPolicy, string scenario)
        {
            try
            {
                return (await iam.CreateRoleAsync(new CreateRoleRequest
                {
                    RoleName = roleName,
                    AssumeRolePolicyDocument = Dumps(trustPolicy),
                    MaxSessionDuration = 3600,
                    Tags = TagsKv(scenario),
                })).Role;
            }
            catch (AmazonServiceException exc)
            {
                return exc.ErrorCode;
            }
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
            // CreateBucket in us-east-1 rejects an explicit LocationConstraint; it must be omitted.
            if (!string.IsNullOrEmpty(targetRegion) && targetRegion != "us-east-1")
            {
                paramsValue.BucketRegionName = targetRegion;
            }

            await c.PutBucketAsync(paramsValue);
            ctx.OnCleanup(() => DropBucket(bucket, c));
            // Tagged so tag-based cleanup (Resource Groups Tagging API) can find it.
            await c.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = S3Tags(TagsKv(scenario)) });
            return bucket;
        }

        // The AssumeRole response on success, or the error CODE string on failure -- so `result == "AccessDenied"`
        // proves the code AND that no credentials were issued. A failure's message goes into `seen` when given.
        async Task<object?> TryAssume(AmazonSecurityTokenServiceClient client, string roleArn, AssumeRoleRequest kw, Dictionary<string, string>? seen = null)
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
                if (seen is not null)
                {
                    seen!["message"] = exc.Message;
                }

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

        var scenario = "sts-source-identity-role-chain";
        var bucket = await NewBucket(scenario);
        var payload = "chained"u8.ToArray();
        var key = "source-identity-chain-object";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(payload) });
        var objectsArn = $"arn:aws:s3:::{bucket}/*";

        // --- Role A: assumable by the account, may assume other roles and may SET a source identity.
        // It deliberately carries NO s3 permission, which is what makes B's read discriminating.
        // Exclusivity uses identity policies, not a bucket Deny, which would also lock out teardown.
        var roleAName = FidelityContext.UniqueName("sim2real-behav-sts-role-");
        var roleA = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleAName,
            AssumeRolePolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{account}:root" },
                    ["Action"] = new JsonArray("sts:AssumeRole", "sts:SetSourceIdentity"),
                }),
            }),
            MaxSessionDuration = 3600,
            Tags = TagsKv(scenario),
        })).Role;
        ctx.OnCleanup(() => DropRole(roleAName));
        var roleAArn = roleA.Arn;
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleAName,
            PolicyName = "sim2real-behav-inline",
            PolicyDocument = Dumps(Allow(new JsonArray("sts:AssumeRole", "sts:SetSourceIdentity"))),
        });

        // --- Role B: trusts ONLY role A, and only when the caller's sts:SourceIdentity matches.
        var roleBName = FidelityContext.UniqueName("sim2real-behav-sts-role-");
        JsonNode? roleBTrust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = roleAArn },
                ["Action"] = new JsonArray("sts:AssumeRole", "sts:SetSourceIdentity"),
                ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["sts:SourceIdentity"] = MatchingIdentity } },
            }),
        };
        var roleB = await Poll(
            () => TryCreateRole(roleBName, roleBTrust?.DeepClone(), scenario),
            r => r is Role,
            timeoutS: 180.0,
            intervalS: 3.0,
            description: $"role {roleBName} accepted role A as a trust-policy principal");
        ctx.OnCleanup(() => DropRole(roleBName));
        var roleBArn = ((Role)roleB!).Arn;
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleBName,
            PolicyName = "sim2real-behav-inline",
            PolicyDocument = Dumps(Allow(new JsonArray((JsonNode?)"s3:GetObject"), objectsArn)),
        });

        // --- Hop 1: role A, with the matching source identity.
        var aSession = await WaitAssumable(sts, roleAArn, new AssumeRoleRequest { SourceIdentity = MatchingIdentity });
        Ensure(
            ((AssumeRoleResponse)aSession!).SourceIdentity == MatchingIdentity,
            $"AssumeRole must echo the SourceIdentity it recorded on the session; got {Py.Repr(((AssumeRoleResponse)aSession!).SourceIdentity)}");
        await WaitCredsActive(((AssumeRoleResponse)aSession!).Credentials);
        var aSts = ctx.StsClient(credentials: ((AssumeRoleResponse)aSession!).Credentials);
        var aS3 = ctx.S3Client(credentials: ((AssumeRoleResponse)aSession!).Credentials);

        // --- Hop 2 and the POSITIVE CONTROL: chain into B passing NO SourceIdentity. The value must
        // carry over from the calling session, or the trust condition could not be satisfied.
        var bSession = await WaitAssumable(aSts, roleBArn, new AssumeRoleRequest());
        Ensure(
            ((AssumeRoleResponse)bSession!).SourceIdentity == MatchingIdentity,
            $"the SourceIdentity must carry over into the chained session automatically, without being passed again; the chained session reports {Py.Repr(((AssumeRoleResponse)bSession!).SourceIdentity)}");
        await WaitCredsActive(((AssumeRoleResponse)bSession!).Credentials);
        var bSts = ctx.StsClient(credentials: ((AssumeRoleResponse)bSession!).Credentials);
        var bS3 = ctx.S3Client(credentials: ((AssumeRoleResponse)bSession!).Credentials);

        var aCaller = await aSts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        var bCaller = await bSts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(
            bCaller.Arn.StartsWith($"arn:aws:sts::{account}:assumed-role/{roleBName}/", StringComparison.Ordinal),
            $"the chained identity is not role B: {Py.Repr(bCaller.Arn)}");
        Ensure(
            aCaller.Arn != bCaller.Arn,
            $"the two hops must be different identities, or nothing was chained: {Py.Repr(aCaller.Arn)} == {Py.Repr(bCaller.Arn)}");

        // --- The chain is REAL: B reads the object.
        await PollAllowed(
            () => bS3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key }),
            what: "the chained role-B session reading the object only B is granted");
        var bRead = await S3Fidelity.GetBytes(bS3, bucket, key);
        Ensure(
            Py.Equal(bRead, payload),
            $"the chained role-B session could not read the object its identity policy grants, so the second hop produced credentials that do not work; got {Py.Repr(bRead)}");

        // --- EXCLUSIVITY: role A, on the identical call, is refused. This is what makes B's read proof
        // of the chain rather than proof that anyone in the account can read the object.
        var (aReadCode, aReadMessage) = await PollDenied(
            () => aS3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key }),
            "AccessDenied",
            what: "role A attempting the identical read");
        Ensure(
            aReadCode == "AccessDenied",
            $"role A carries no s3 permission, so the identical read must be refused -- otherwise the successful read above does not prove the chain reached role B; got {Py.Repr(aReadCode)}");
        Ensure(
            aReadMessage == $"User: {aCaller.Arn} is not authorized to perform: s3:GetObject on resource: \"arn:aws:s3:::{bucket}/{key}\" because no identity-based policy allows the s3:GetObject action",
            aReadMessage);

        // --- EFFECT SCOPING: the object is intact and readable by its owner.
        var runnerRead = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(Py.Equal(runnerRead, payload), $"the object itself became unreadable to its owner, so nothing was proven; got {Py.Repr(runnerRead)}");

        // --- NEGATIVE 1: the same live A session cannot CHANGE the source identity on the second hop.
        // AWS answers ValidationError ("The source identity is already set ..."), not AccessDenied.
        var conflictingRefusal = new Dictionary<string, string>();
        var conflicting = await TryAssume(aSts, roleBArn, new AssumeRoleRequest { SourceIdentity = ConflictingIdentity }, conflictingRefusal);
        Ensure(
            conflicting is "ValidationError",
            $"a chained AssumeRole that presents a DIFFERENT SourceIdentity than the calling session already carries must be refused with ValidationError; got {Py.Repr(conflicting)}. A success would mean a source identity can be laundered mid-chain, which is the whole guarantee");
        Ensure(
            conflictingRefusal!.GetValueOrDefault("message", "") == "The source identity is already set for this assume role session",
            Py.Repr(conflictingRefusal));

        // --- NEGATIVE 2: a session whose SourceIdentity is the other value does not satisfy the
        // StringEquals condition, even though role A is a permitted principal.
        var a2Session = await WaitAssumable(sts, roleAArn, new AssumeRoleRequest { SourceIdentity = ConflictingIdentity });
        Ensure(
            ((AssumeRoleResponse)a2Session!).SourceIdentity == ConflictingIdentity,
            $"the second A session did not take the other identity: {Py.Repr(((AssumeRoleResponse)a2Session!).SourceIdentity)}");
        await WaitCredsActive(((AssumeRoleResponse)a2Session!).Credentials);
        var a2Sts = ctx.StsClient(credentials: ((AssumeRoleResponse)a2Session!).Credentials);
        var wrongIdentityRefusal = new Dictionary<string, string>();
        var wrongIdentityCode = await Poll(
            () => TryAssume(a2Sts, roleBArn, new AssumeRoleRequest(), wrongIdentityRefusal),
            r => r is string,
            timeoutS: 180.0,
            intervalS: 3.0,
            description: "role B refused a chain carrying the other source identity");
        Ensure(
            wrongIdentityCode is "AccessDenied",
            $"a session whose SourceIdentity is {Py.Repr(ConflictingIdentity)} must not satisfy a StringEquals condition on {Py.Repr(MatchingIdentity)}; got {Py.Repr(wrongIdentityCode)}. Role A is a permitted principal of role B, so the only thing distinguishing this call from the successful one is the source identity");
        Ensure(
            wrongIdentityRefusal!.GetValueOrDefault("message", "") == $"User: {((AssumeRoleResponse)a2Session!).AssumedRoleUser.Arn} is not authorized to perform: sts:SetSourceIdentity on resource: {roleBArn}",
            Py.Repr(wrongIdentityRefusal));

        // --- The one-hour cap on role chaining, asserted on the same chained session because it is free
        // to claim once the hop exists: a chained AssumeRole cannot request more than 3600 s.
        var overCapRefusal = new Dictionary<string, string>();
        var chainedOverCap = await TryAssume(aSts, roleBArn, new AssumeRoleRequest { DurationSeconds = 7200 }, overCapRefusal);
        Ensure(
            chainedOverCap is "ValidationError",
            $"a chained AssumeRole must refuse a DurationSeconds above the one-hour role-chaining cap with ValidationError; got {Py.Repr(chainedOverCap)}");
        Ensure(
            overCapRefusal!.GetValueOrDefault("message", "") == "The requested DurationSeconds exceeds the MaxSessionDuration set for this role.",
            Py.Repr(overCapRefusal));

        // --- and exactly the cap is accepted, which is what makes the refusal above a CAP rather than a
        // blanket refusal of DurationSeconds on a chained hop.
        var atCap = await TryAssume(aSts, roleBArn, new AssumeRoleRequest { DurationSeconds = 3600 });
        Ensure(
            atCap is AssumeRoleResponse,
            $"a chained AssumeRole must accept DurationSeconds exactly at the one-hour cap, or the refusal above is not a cap; got {Py.Repr(atCap)}");
    }
}
