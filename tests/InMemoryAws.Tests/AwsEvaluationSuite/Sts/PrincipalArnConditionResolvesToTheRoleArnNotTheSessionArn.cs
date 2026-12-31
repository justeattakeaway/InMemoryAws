// Translated from behavioral/sts/check_principal_arn_condition_resolves_to_the_role_arn_not_the_session_arn.py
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

/// <summary>sts.principal-arn-condition-resolves-to-the-role-arn-not-the-session-arn</summary>
[Category("AwsEvaluationSuite")]
public sealed class PrincipalArnConditionResolvesToTheRoleArnNotTheSessionArn
{
    // What _outcome returns for a call that succeeded: an object no error code can equal.
    private const string Succeeded = "<succeeded>";

    private const double PolicyDeadlineS = 240.0;

    /// <summary>
    /// For an AssumeRole session `aws:PrincipalArn` is the ROLE arn, not the session arn that
    /// GetCallerIdentity reports: an Allow conditioned on the session arn refuses GetObject and HeadObject,
    /// and the same Allow conditioned on the role arn grants GetObject again.
    /// </summary>
    [Test]
    [DisplayName("sts.principal-arn-condition-resolves-to-the-role-arn-not-the-session-arn")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "S3 does not apply the caller's IAM policies: a condition on aws:PrincipalArn never refuses GetObject")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sts = ctx.Sts;
        var iam = ctx.Iam;
        var s3 = ctx.S3;

        // The error CODE of a failing call, or _SUCCEEDED -- an object no code can equal -- if it succeeded. Polls wait
        // on it in both directions.
        async Task<string> Outcome(Func<Task> fn)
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

        // The error CODE of a call that must be refused; raises when it SUCCEEDS.
        async Task<string> ErrorCode<T>(Func<Task<T>> fn)
        {
            var got = await Outcome(fn);

            if (got == Succeeded)
            {
                throw Fail("expected the call to be refused, but it SUCCEEDED");
            }

            return got;
        }

        // Bounded poll to a condition. RAISES on deadline miss -- never a bare sleep.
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

        // Poll until fn() fails with EXACTLY `expected`; returns the refusal's (code, message). Only ever called after a
        // positive control on the same wiring has proven the credential live and the read reachable, so an over-
        // permissive target never reaches the condition and the deadline miss IS the verdict.
        async Task<(string, string)> PollDenied(Func<Task> fn, string expected, double timeoutS = PolicyDeadlineS, string what = "call")
        {
            async Task<(string, string)> Probe()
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

                return (Succeeded, "");
            }

            return await Poll(
                Probe,
                r => r.Item1 != Succeeded && r.Item1 == expected,
                timeoutS,
                intervalS: 3.0,
                description: $"{what} became refused with {expected}");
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
                () => Outcome(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })),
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
                () => Outcome(() => s3.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket })),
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
            // Tagged so a Resource Groups Tagging API search finds any remainder.
            await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = S3Tags(TagsKv(scenario)) });
            return bucket;
        }

        async Task<object?> TryAssume(AmazonSecurityTokenServiceClient client, string roleArn, string sessionName)
        {
            try
            {
                return await client.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = sessionName });
            }
            catch (AmazonServiceException exc)
            {
                return exc.ErrorCode;
            }
        }

        async Task<object?> WaitAssumable(AmazonSecurityTokenServiceClient client, string roleArn, string sessionName)
        {
            // Trust-policy propagation is real: the first AssumeRole against a new role fails for
            // seconds. This positive control runs BEFORE any negative assertion so a still-
            // propagating grant can never be read as a refusal.
            return await Poll(
                () => TryAssume(client, roleArn, sessionName),
                r => r is AssumeRoleResponse,
                timeoutS: 240.0,
                intervalS: 3.0,
                description: $"role {roleArn} became assumable");
        }

        async Task WaitCredsActive(Credentials creds)
        {
            // GetCallerIdentity needs no permissions, so it is the one safe liveness probe for a
            // session whose permissions are deliberately narrow.
            var probe = ctx.StsClient(credentials: creds);
            await Poll(
                () => Outcome(() => probe.GetCallerIdentityAsync(new GetCallerIdentityRequest())),
                c => c == Succeeded,
                timeoutS: 180.0,
                intervalS: 2.0,
                description: "temporary credentials became active");
        }

        // ===== end helpers =====
        var scenario = "sts-principal-arn-is-the-role-arn";
        var bucket = await NewBucket(scenario);
        var key = "principal-arn-form";
        var payload = "which-arn-form-does-the-request-context-carry"u8.ToArray();
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(payload) });
        var objectArn = $"arn:aws:s3:::{bucket}/{key}";

        var roleName = FidelityContext.UniqueName("sim2real-behav-parn-");
        var role = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(TrustRoot()),
            MaxSessionDuration = 3600,
            Tags = TagsKv(scenario),
        })).Role;
        ctx.OnCleanup(() => DropRole(roleName));
        var roleArn = role.Arn;

        var policyName = "principal-arn-form";

        async Task PutPolicy(JsonNode? statement)
        {
            await iam.PutRolePolicyAsync(new PutRolePolicyRequest
            {
                RoleName = roleName,
                PolicyName = policyName,
                PolicyDocument = Dumps(new JsonObject
                {
                    ["Version"] = "2012-10-17",
                    ["Statement"] = new JsonArray((JsonNode?)statement?.DeepClone()),
                }),
            });
        }

        // --- BEAT 1: POSITIVE CONTROL. An unconditional Allow, so the session, the object, the
        // bucket and the re-signing seam are all proven good before a condition key is involved.
        await PutPolicy(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:GetObject", ["Resource"] = objectArn });

        var sessionName = FidelityContext.UniqueName("sim2real-behav-sess-");
        var creds = ((AssumeRoleResponse)(await WaitAssumable(sts, roleArn, sessionName))!).Credentials;
        await WaitCredsActive(creds);
        var sessS3 = ctx.S3Client(credentials: creds);
        var sessSts = ctx.StsClient(credentials: creds);

        async Task<byte[]> Read()
        {
            return await S3Fidelity.GetBytes(sessS3, bucket, key);
        }

        // The bytes of the first GetObject that succeeds. Grading the polled read itself keeps a replica that has not
        // yet seen the policy from refusing a second, unpolled read.
        async Task<byte[]> PollRead(string what)
        {
            async Task<object?> Probe()
            {
                try
                {
                    return await Read();
                }
                catch (AmazonServiceException exc)
                {
                    return exc.ErrorCode;
                }
            }

            return (byte[])(await Poll(Probe, r => r is byte[], PolicyDeadlineS, intervalS: 3.0, description: $"{what} became permitted"))!;
        }

        var controlBytes = await PollRead("session GetObject under an unconditional Allow");
        Ensure(
            Py.Equal(controlBytes, payload),
            $"positive control read wrong bytes from s3://{bucket}/{key}: expected {Py.Repr(payload)}, got {Py.Repr(controlBytes)}");

        // --- The two ARN forms, both read off the TARGET at runtime. No literal is pinned.
        var sessionArn = (await sessSts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        var expectedPrefix = $"arn:aws:sts::{account}:assumed-role/{roleName}/";
        Ensure(
            sessionArn.StartsWith(expectedPrefix, StringComparison.Ordinal),
            $"GetCallerIdentity for the assumed-role session returned an arn of the wrong shape: expected it to start with {Py.Repr(expectedPrefix)}, got {Py.Repr(sessionArn)}");
        var fetchedRoleArn = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role.Arn;
        Ensure(
            fetchedRoleArn == roleArn,
            $"GetRole disagrees with CreateRole about the role arn: expected {Py.Repr(roleArn)}, got {Py.Repr(fetchedRoleArn)}");
        // VACUITY GUARD. If a target reported the same string for both, every remaining beat would
        // be comparing a value with itself. That is a FAIL here, never a silent pass.
        Ensure(
            sessionArn != roleArn,
            $"the session arn and the role arn are the same string ({Py.Repr(sessionArn)}), so this check cannot distinguish the two forms -- GetCallerIdentity must return the sts assumed-role form and GetRole the iam role form");

        // --- BEAT 2: break EXACTLY ONE thing -- the condition value becomes the SESSION arn, which
        // is the string an emulator that echoes the caller identity would match on. Everything else
        // (action, resource, principal, credentials, object) is untouched.
        await PutPolicy(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Action"] = "s3:GetObject",
            ["Resource"] = objectArn,
            ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["aws:PrincipalArn"] = sessionArn } },
        });

        // --- BEAT 3: the SPECIFIC error code, polled to (never slept to).
        var (deniedCode, deniedMessage) = await PollDenied(
            Read,
            "AccessDenied",
            what: $"session GetObject once the only Allow required aws:PrincipalArn == {sessionArn}");
        var expectedDeniedMessage = $"User: {sessionArn} is not authorized to perform: s3:GetObject on resource: \"{objectArn}\" because no identity-based policy allows the s3:GetObject action";
        Ensure(
            deniedMessage == expectedDeniedMessage,
            $"expected the refusal message {Py.Repr(expectedDeniedMessage)}, got {Py.Repr(deniedMessage)}");

        // --- BEAT 4: the effect is absent through a DIFFERENT operation on the same object.
        // HeadObject is authorized by s3:GetObject too, so it must be refused as well; a target that
        // denied only the exact operation the check polled on is caught here.
        var headCode = await ErrorCode(() => sessS3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key }));
        // HeadObject carries no body, so the status is the whole refusal: there is no message.
        Ensure(
            headCode == "403",
            $"HeadObject on s3://{bucket}/{key} was not refused while the session's only Allow required aws:PrincipalArn == the session arn: expected 403, got {Py.Repr(headCode)}");

        // --- BEAT 5: RESTORE, changing nothing but the ARN FORM in the condition value.
        await PutPolicy(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Action"] = "s3:GetObject",
            ["Resource"] = objectArn,
            ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["aws:PrincipalArn"] = roleArn } },
        });

        // --- BEAT 6: the IDENTICAL call now succeeds, and the terminal assertion is an independent
        // read at the destination (S3), through an operation that is not the mutation
        // (put_role_policy), returning the exact bytes.
        var restored = await PollRead($"session GetObject once the condition value became the role arn {roleArn}");
        Ensure(
            Py.Equal(restored, payload),
            $"after the condition value was switched from the session arn to the role arn the session read the wrong bytes from s3://{bucket}/{key}: expected {Py.Repr(payload)}, got {Py.Repr(restored)}");
    }
}
