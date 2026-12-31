// Translated from behavioral/sts/check_principal_type_condition_distinguishes_an_assumed_role_from_a_federated_user.py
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

/// <summary>sts.principal-type-condition-distinguishes-an-assumed-role-from-a-federated-user</summary>
[Category("AwsEvaluationSuite")]
public sealed class PrincipalTypeConditionDistinguishesAnAssumedRoleFromAFederatedUser
{
    private const double PropagationDeadlineS = 240.0;
    // Documented aws:PrincipalType values; for each caller exactly one must allow.
    private static readonly (string, string, string) Types = ("AssumedRole", "FederatedUser", "User");
    // What _error_code returns when the call succeeds: equal to no AWS error code.
    private const string Succeeded = "<call succeeded>";

    /// <summary>
    /// `aws:PrincipalType` is "AssumedRole" for an AssumeRole session and "FederatedUser" for a
    /// GetFederationToken session: of three session policies gated on each value, exactly one lets each
    /// caller read the S3 object.
    /// </summary>
    [Test]
    [DisplayName("sts.principal-type-condition-distinguishes-an-assumed-role-from-a-federated-user")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "S3 does not apply the caller's IAM policies: a condition on aws:PrincipalType never refuses GetObject")]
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

        async Task DropUser(string userName)
        {
            await foreach (var page in iam.Paginators.ListUserPolicies(new ListUserPoliciesRequest { UserName = userName }).Responses)
            {
                foreach (var pname in (page.PolicyNames ?? []))
                {
                    await iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = userName, PolicyName = pname });
                }
            }

            await foreach (var page2 in iam.Paginators.ListAccessKeys(new ListAccessKeysRequest { UserName = userName }).Responses)
            {
                foreach (var meta in (page2.AccessKeyMetadata ?? []))
                {
                    await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = meta.AccessKeyId });
                }
            }

            await iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName });
            await Poll(
                () => ErrorCode(() => iam.GetUserAsync(new GetUserRequest { UserName = userName })),
                c => c == "NoSuchEntity",
                timeoutS: 90.0,
                intervalS: 2.0,
                description: $"user {userName} disappeared");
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

        var scenario = "sts-principal-type-permutation";
        var bucket = await NewBucket(scenario);
        var key = "principal-type";
        var payload = "which-principal-type-does-the-request-context-carry"u8.ToArray();
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(payload) });
        var objectArn = $"arn:aws:s3:::{bucket}/{key}";

        // A session policy whose ONLY Allow is gated on aws:PrincipalType == principal_type. The three variants differ
        // in exactly that one string.
        string SessionPolicy(JsonNode? principalType)
        {
            return Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "s3:GetObject",
                    ["Resource"] = objectArn,
                    ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["aws:PrincipalType"] = principalType?.DeepClone() } },
                }),
            });
        }

        // Caller 1: an AssumeRole session whose role policy allows the read unconditionally, so the
        // session policy alone decides each outcome.
        var roleName = FidelityContext.UniqueName("sim2real-behav-ptype-");
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(TrustRoot()),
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

        // Caller 2: a GetFederationToken session, which only an IAM user's long-term key may
        // obtain. Its permissions intersect the user's policy, so that policy allows the read
        // unconditionally.
        var userName = FidelityContext.UniqueName("sim2real-behav-ptype-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = TagsKv(scenario) });
        ctx.OnCleanup(() => DropUser(userName));
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = userName,
            PolicyName = "federate-and-read",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:GetObject", ["Resource"] = objectArn },
                    new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetFederationToken", ["Resource"] = "*" }),
            }),
        });
        var userKey = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;

        // Positive control A: the role session reads with no session policy, so IAM propagation is
        // complete before any condition key is in play.
        var plainCreds = ((AssumeRoleResponse)(await WaitAssumable(sts, roleArn, FidelityContext.UniqueName("sim2real-behav-sess-")))!).Credentials;
        await WaitCredsActive(plainCreds);
        var plainS3 = ctx.S3Client(credentials: plainCreds);
        await PollAllowed(
            () => plainS3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key }),
            what: "role session GetObject with no session policy");
        var controlBytes = await S3Fidelity.GetBytes(plainS3, bucket, key);
        Ensure(
            Py.Equal(controlBytes, payload),
            $"positive control A read wrong bytes from s3://{bucket}/{key}: expected {Py.Repr(payload)}, got {Py.Repr(controlBytes)}");

        // Positive control B: the IAM user's long-term key reads the object.
        var userS3 = ctx.S3Client(credentials: new BasicAWSCredentials(userKey.AccessKeyId, userKey.SecretAccessKey));
        await PollAllowed(
            () => userS3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key }),
            what: $"IAM user {userName} GetObject on its own long-term key");

        // Six legs, one object, one action, no policy edit between them: a session policy is baked
        // into the credential at issuance, so no leg depends on propagation.
        async Task<(string, AmazonS3Client)> RoleSessionReadCode(string principalType)
        {
            var got = await TryAssume(
                sts,
                roleArn,
                FidelityContext.UniqueName("sim2real-behav-sess-"),
                new AssumeRoleRequest { Policy = SessionPolicy(principalType) });
            Ensure(
                got is AssumeRoleResponse,
                $"AssumeRole with a session policy gated on aws:PrincipalType == {Py.Repr(principalType)} was itself refused with {Py.Repr(got)}; the session policy is a scope-down, not a trust decision, so AssumeRole must succeed and the REQUEST must be judged later");
            var creds = ((AssumeRoleResponse)got!).Credentials;
            await WaitCredsActive(creds);
            var client = ctx.S3Client(credentials: creds);
            return (await ErrorCode(() => client.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key })), client);
        }

        async Task<(string, AmazonS3Client)> FedSessionReadCode(string principalType)
        {
            var fed = await ctx.StsClient(credentials: new BasicAWSCredentials(userKey.AccessKeyId, userKey.SecretAccessKey)).GetFederationTokenAsync(new GetFederationTokenRequest
            {
                Name = Py.Head(FidelityContext.UniqueName("fed-"), 32),
                Policy = SessionPolicy(principalType),
                DurationSeconds = 900,
            });
            var creds = fed.Credentials;
            await WaitCredsActive(creds);
            var client = ctx.S3Client(credentials: creds);
            return (await ErrorCode(() => client.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key })), client);
        }

        var roleOutcomes = new Dictionary<string, string>();
        var roleClients = new Dictionary<string, AmazonS3Client>();

        foreach (var principalType in new[] { Types.Item1, Types.Item2, Types.Item3 })
        {
            (roleOutcomes[principalType], roleClients[principalType]) = await RoleSessionReadCode(principalType);
        }

        var fedOutcomes = new Dictionary<string, string>();

        foreach (var principalType in new[] { Types.Item1, Types.Item2, Types.Item3 })
        {
            (fedOutcomes[principalType], _) = await FedSessionReadCode(principalType);
        }

        // One-hot per caller: exactly one value may allow, and every other must be AccessDenied.
        var expectedRole = new Dictionary<string, string>
        {
            ["AssumedRole"] = Succeeded,
            ["FederatedUser"] = "AccessDenied",
            ["User"] = "AccessDenied",
        };
        var expectedFed = new Dictionary<string, string>
        {
            ["FederatedUser"] = Succeeded,
            ["AssumedRole"] = "AccessDenied",
            ["User"] = "AccessDenied",
        };
        Ensure(
            Py.Equal(roleOutcomes, expectedRole),
            $"aws:PrincipalType is wrong for an AssumeRole session: expected {Py.Repr(expectedRole)} ({Py.Repr(Succeeded)} = the read succeeded), got {Py.Repr(roleOutcomes)}");
        Ensure(
            Py.Equal(fedOutcomes, expectedFed),
            $"aws:PrincipalType is wrong for a GetFederationToken session: expected {Py.Repr(expectedFed)} ({Py.Repr(Succeeded)} = the read succeeded), got {Py.Repr(fedOutcomes)}");

        // The matching session reads back the exact bytes, not merely a success status.
        var terminal = await S3Fidelity.GetBytes(roleClients["AssumedRole"], bucket, key);
        Ensure(
            Py.Equal(terminal, payload),
            $"the AssumedRole-gated session read the wrong bytes from s3://{bucket}/{key}: expected {Py.Repr(payload)}, got {Py.Repr(terminal)}");
    }
}
