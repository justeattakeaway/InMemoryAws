// Translated from behavioral/sts/check_userid_condition_matches_the_role_id_and_session_name_composite.py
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

/// <summary>sts.userid-condition-matches-the-role-id-and-session-name-composite</summary>
[Category("AwsEvaluationSuite")]
public sealed class UseridConditionMatchesTheRoleIdAndSessionNameComposite
{
    private const double PropagationDeadlineS = 240.0;
    // What _error_code returns when the call succeeds: equal to no AWS error code.
    private const string Succeeded = "<call succeeded>";

    /// <summary>
    /// `aws:userid` for an AssumeRole session is the `&lt;RoleId&gt;:&lt;RoleSessionName&gt;` composite
    /// (and GetCallerIdentity's UserId agrees): the exact composite and `&lt;RoleId&gt;:*` grant GetObject,
    /// while the RoleId alone, the session name alone or another session's composite grant nothing.
    /// </summary>
    [Test]
    [DisplayName("sts.userid-condition-matches-the-role-id-and-session-name-composite")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "S3 does not apply the caller's IAM policies: a condition on aws:userid never refuses GetObject")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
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
                return exc.ErrorCode;
            }

            return Succeeded;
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

        async Task<string> PollAllowed<T>(Func<Task<T>> fn, double timeoutS = PropagationDeadlineS, string what = "call")
        {
            return await Poll(() => ErrorCode(fn), c => c == Succeeded, timeoutS, intervalS: 3.0, description: $"{what} became permitted");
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

        async Task<object?> TryAssume(AmazonSecurityTokenServiceClient client, string roleArn, string sessionName, AssumeRoleRequest kw)
        {
            try
            {
                return await client.AssumeRoleAsync(
                    With(kw, r =>
                    {
                        r.RoleArn = roleArn;
                        r.RoleSessionName = sessionName;
                    }));
            }
            catch (AmazonServiceException exc)
            {
                return exc.ErrorCode;
            }
        }

        async Task<object?> WaitAssumable(AmazonSecurityTokenServiceClient client, string roleArn, string sessionName)
        {
            return await Poll(
                () => TryAssume(client, roleArn, sessionName, new AssumeRoleRequest()),
                r => r is AssumeRoleResponse,
                PropagationDeadlineS,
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

        // ===== end helpers =====
        var scenario = "sts-userid-composite";
        var bucket = await NewBucket(scenario);
        var key = "userid-composite";
        var payload = "role-id-colon-session-name"u8.ToArray();
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(payload) });
        var objectArn = $"arn:aws:s3:::{bucket}/{key}";

        var roleName = FidelityContext.UniqueName("sim2real-behav-userid-");
        var role = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(TrustRoot()),
            MaxSessionDuration = 3600,
            Tags = TagsKv(scenario),
        })).Role;
        ctx.OnCleanup(() => DropRole(roleName));
        var roleArn = role.Arn;
        // The role's own identity policy allows the read UNCONDITIONALLY, so every outcome below is
        // decided by the session policy alone.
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

        // RoleId is read off the target, never pinned: it is minted at CreateRole time.
        var roleId = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role.RoleId;
        Ensure(
            !string.IsNullOrEmpty(roleId) && roleId != roleName,
            $"GetRole returned an implausible RoleId {Py.Repr(roleId)} for role {Py.Repr(roleName)}; the composite this check is about cannot be built from it");

        var sessionName = FidelityContext.UniqueName("sim2real-behav-sess-");
        var otherSessionName = FidelityContext.UniqueName("sim2real-behav-other-");
        Ensure(sessionName != otherSessionName, "the two session names collided");
        var composite = $"{roleId}:{sessionName}";
        var otherComposite = $"{roleId}:{otherSessionName}";

        // --- POSITIVE CONTROL: the session reads the object with NO session policy, proving the role,
        // the object, the credentials and IAM propagation before any condition key is involved.
        var controlCreds = ((AssumeRoleResponse)(await WaitAssumable(sts, roleArn, sessionName))!).Credentials;
        await WaitCredsActive(controlCreds);
        var controlS3 = ctx.S3Client(credentials: controlCreds);
        await PollAllowed(
            () => controlS3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key }),
            what: "role session GetObject with no session policy");
        var controlBytes = await S3Fidelity.GetBytes(controlS3, bucket, key);
        Ensure(
            Py.Equal(controlBytes, payload),
            $"positive control read wrong bytes from s3://{bucket}/{key}: expected {Py.Repr(payload)}, got {Py.Repr(controlBytes)}");

        // --- The identity API's own answer must equal the composite, so the two halves of the claim
        // (what STS reports, and what the authorization engine matches on) are pinned to each other.
        var reported = (await ctx.StsClient(credentials: controlCreds).GetCallerIdentityAsync(new GetCallerIdentityRequest())).UserId;
        Ensure(
            reported == composite,
            $"GetCallerIdentity's UserId is not the documented <RoleId>:<RoleSessionName> composite: expected {Py.Repr(composite)}, got {Py.Repr(reported)}");

        // --- FIVE LEGS. Each mints a session named `session_name` from the same role with a session
        // policy that differs ONLY in the aws:userid condition it carries.
        async Task<(string, string, AmazonS3Client)> ReadCode(JsonNode? condition)
        {
            var got = await TryAssume(
                sts,
                roleArn,
                sessionName,
                new AssumeRoleRequest
                {
                    Policy = Dumps(new JsonObject
                    {
                        ["Version"] = "2012-10-17",
                        ["Statement"] = new JsonArray(new JsonObject
                        {
                            ["Effect"] = "Allow",
                            ["Action"] = "s3:GetObject",
                            ["Resource"] = objectArn,
                            ["Condition"] = condition?.DeepClone(),
                        }),
                    }),
                });
            Ensure(
                got is AssumeRoleResponse,
                $"AssumeRole with a session policy carrying {Py.Str(condition)} was itself refused with {Py.Repr(got)}; a session policy is a scope-down, so AssumeRole must succeed and the REQUEST must be judged later");
            var creds = ((AssumeRoleResponse)got!).Credentials;
            await WaitCredsActive(creds);
            var client = ctx.S3Client(credentials: creds);

            try
            {
                await client.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key });
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;
                return (err.ErrorCode, err.Message, client);
            }

            return (Succeeded, Succeeded, client);
        }

        var (exactCode, _, exactClient) = await ReadCode(new JsonObject { ["StringEquals"] = new JsonObject { ["aws:userid"] = composite } });
        Ensure(
            exactCode == Succeeded,
            $"the session was refused by a policy that allows exactly its own documented aws:userid {Py.Repr(composite)}: expected the read to succeed, got error code {Py.Repr(exactCode)}");

        var roleIdGlob = $"{roleId}:*";
        var (wildcardCode, _, _) = await ReadCode(new JsonObject { ["StringLike"] = new JsonObject { ["aws:userid"] = roleIdGlob } });
        Ensure(
            wildcardCode == Succeeded,
            $"the session was refused by StringLike aws:userid {Py.Repr(roleIdGlob)}, so the value is not the <RoleId>:<session> composite the docs describe: got error code {Py.Repr(wildcardCode)}");

        // The refusal S3 returns when the session policy's only Allow does not match.
        var expectedDenial = $"User: arn:aws:sts::{account}:assumed-role/{roleName}/{sessionName} is not authorized to perform: s3:GetObject on resource: \"{objectArn}\" because no session policy allows the s3:GetObject action";

        var (roleIdOnlyCode, roleIdOnlyMsg, _) = await ReadCode(new JsonObject { ["StringEquals"] = new JsonObject { ["aws:userid"] = roleId } });
        Ensure(
            roleIdOnlyCode == "AccessDenied",
            $"aws:userid matched the bare RoleId {Py.Repr(roleId)}, so the session name is missing from the value the authorization engine sees: expected AccessDenied, got {Py.Repr(roleIdOnlyCode)}");
        Ensure(
            roleIdOnlyMsg == expectedDenial,
            $"the bare-RoleId refusal carries the wrong message: expected {Py.Repr(expectedDenial)}, got {Py.Repr(roleIdOnlyMsg)}");

        var (sessionOnlyCode, sessionOnlyMsg, _) = await ReadCode(new JsonObject
        {
            ["StringEquals"] = new JsonObject { ["aws:userid"] = sessionName },
        });
        Ensure(
            sessionOnlyCode == "AccessDenied",
            $"aws:userid matched the bare session name {Py.Repr(sessionName)}, so the RoleId is missing from the value the authorization engine sees: expected AccessDenied, got {Py.Repr(sessionOnlyCode)}");
        Ensure(
            sessionOnlyMsg == expectedDenial,
            $"the bare-session-name refusal carries the wrong message: expected {Py.Repr(expectedDenial)}, got {Py.Repr(sessionOnlyMsg)}");

        var (otherCode, otherMsg, _) = await ReadCode(new JsonObject { ["StringEquals"] = new JsonObject { ["aws:userid"] = otherComposite } });
        Ensure(
            otherCode == "AccessDenied",
            $"aws:userid matched a composite for a DIFFERENT session name ({Py.Repr(otherComposite)}) while the session was named {Py.Repr(sessionName)}, so the session name is not part of the matched value: expected AccessDenied, got {Py.Repr(otherCode)}");
        Ensure(
            otherMsg == expectedDenial,
            $"the other-composite refusal carries the wrong message: expected {Py.Repr(expectedDenial)}, got {Py.Repr(otherMsg)}");

        // --- TERMINAL ASSERTION: an independent read at the destination (S3) by the session whose
        // aws:userid condition matched exactly, returning the exact bytes rather than a status.
        var terminal = await S3Fidelity.GetBytes(exactClient, bucket, key);
        Ensure(
            Py.Equal(terminal, payload),
            $"the session allowed by StringEquals aws:userid == {Py.Repr(composite)} read the wrong bytes from s3://{bucket}/{key}: expected {Py.Repr(payload)}, got {Py.Repr(terminal)}");
    }
}
