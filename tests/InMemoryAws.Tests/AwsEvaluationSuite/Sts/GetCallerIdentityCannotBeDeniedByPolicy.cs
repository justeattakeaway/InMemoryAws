// Translated from behavioral/sts/check_get_caller_identity_cannot_be_denied_by_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-caller-identity-cannot-be-denied-by-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetCallerIdentityCannotBeDeniedByPolicy
{
    /// <summary>
    /// GetCallerIdentity succeeds despite a session-policy explicit Deny, because it needs no permissions,
    /// while the same Deny blocks s3:ListAllMyBuckets with the exact AccessDenied.
    /// </summary>
    [Test]
    [DisplayName("sts.get-caller-identity-cannot-be-denied-by-policy")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "S3 does not apply the caller's IAM policies: the check's control, a Deny on s3:ListAllMyBuckets, never refuses ListBuckets")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var sts = ctx.Sts;

        // The (code, message) of the ClientError `fn` raises; raises AssertionError on success.
        static Task<(string Code, string Message)> ClientError<T>(Func<Task<T>> fn) =>
            IamFidelity.Error(fn, result => $"expected the call to fail, but it succeeded: {Py.Repr(result)}");

        async Task<(string, string)?> StableClientError<T>(Func<Task<T>> fn, List<string>? transient = null, int attempts = 8, double intervalS = 3.0)
        {
            transient ??= [];
            (string, string)? last = null;

            foreach (var _ in Enumerable.Range(0, attempts))
            {
                last = await ClientError(fn);

                if (!transient.Contains(last!.Value.Item1))
                {
                    return last;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }

            return last;
        }

        async Task<T> PollUntil<T>(Func<Task<T>> probe, Func<T, bool> predicate, int timeoutS = 60, double intervalS = 1.0, string description = "condition")
        {
            var deadline = FidelityTime.Monotonic() + timeoutS;
            T last = default!;

            while (FidelityTime.Monotonic() < deadline)
            {
                last = await probe();

                if (predicate(last))
                {
                    return last;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }

            throw Fail($"{description} not met within {timeoutS}s. Last result: {Py.Repr(last)}");
        }

        async Task<T> RetryUntilTokenValid<T>(Func<Task<T>> fn, int timeoutS = 60, double intervalS = 2.0)
        {
            var transient = ("InvalidClientTokenId", "AccessDenied", "InvalidAccessKeyId");
            var deadline = FidelityTime.Monotonic() + timeoutS;

            while (true)
            {
                try
                {
                    return await fn();
                }
                catch (Exception exc)
                {
                    var code = (exc as AmazonServiceException)?.ErrorCode;

                    if (!new[] { transient.Item1, transient.Item2, transient.Item3 }.Contains(code) || FidelityTime.Monotonic() >= deadline)
                    {
                        throw;
                    }

                    await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
                }
            }
        }

        async Task<string> AccountId()
        {
            return (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        }

        List<IamTag> TagsKv()
        {
            return [new IamTag { Key = "sim2real:managed", Value = "true" }, new IamTag { Key = "sim2real:prefix", Value = "sim2real-behav" }];
        }

        async Task<JsonNode?> DefaultTrustPolicy()
        {
            var accountId = await AccountId();
            return new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{accountId}:root" },
                    ["Action"] = new JsonArray("sts:AssumeRole", "sts:TagSession", "sts:SetSourceIdentity"),
                }),
            };
        }

        async Task WaitRoleAssumable(string roleArn, int timeoutS = 120, double intervalS = 3.0)
        {
            async Task<bool?> Probe()
            {
                try
                {
                    await sts.AssumeRoleAsync(new AssumeRoleRequest
                    {
                        RoleArn = roleArn,
                        RoleSessionName = FidelityContext.UniqueName("sim2real-behav-probe-"),
                    });
                    return true;
                }
                catch (Exception)
                {
                    return false;
                }
            }

            await PollUntil(Probe, v => v == true, timeoutS, intervalS, $"role {roleArn} became assumable");
        }

        AmazonIdentityManagementServiceClient iam = default!;
        async Task<(string, string)> CreateAssumableRole(JsonNode? trustPolicy = null, int maxSessionDuration = 3600, JsonNode? inlinePolicy = null)
        {
            var roleName = FidelityContext.UniqueName("sim2real-behav-sts-role-");
            JsonNode? policy = trustPolicy ?? await DefaultTrustPolicy();
            var resp = await iam.CreateRoleAsync(new CreateRoleRequest
            {
                RoleName = roleName,
                AssumeRolePolicyDocument = Dumps(policy),
                MaxSessionDuration = maxSessionDuration,
                Tags = TagsKv(),
            });

            async Task DropRole()
            {
                try
                {
                    foreach (var pname in ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = roleName })).PolicyNames ?? []))
                    {
                        try
                        {
                            await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = pname });
                        }
                        catch (AmazonServiceException exc)
                        {
                            if (exc.ErrorCode != "NoSuchEntity")
                            {
                                throw;
                            }
                        }
                    }
                }
                catch (AmazonServiceException exc)
                {
                    if (exc.ErrorCode != "NoSuchEntity")
                    {
                        throw;
                    }
                }

                try
                {
                    await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
                }
                catch (AmazonServiceException exc)
                {
                    if (exc.ErrorCode != "NoSuchEntity")
                    {
                        throw;
                    }
                }
            }

            ctx.OnCleanup(DropRole);
            var roleArn = resp.Role.Arn;

            if (inlinePolicy is not null)
            {
                await iam.PutRolePolicyAsync(new PutRolePolicyRequest
                {
                    RoleName = roleName,
                    PolicyName = "inline",
                    PolicyDocument = Dumps(inlinePolicy),
                });
            }

            await WaitRoleAssumable(roleArn);
            return (roleName, roleArn);
        }

        JsonNode? AllowAllPolicy()
        {
            return new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "*", ["Resource"] = "*" }),
            };
        }

        iam = ctx.Iam;

        var account = await AccountId();
        var (roleName, roleArn) = await CreateAssumableRole(inlinePolicy: AllowAllPolicy());
        JsonNode? sessionPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject { ["Effect"] = "Allow", ["Action"] = "*", ["Resource"] = "*" },
                new JsonObject { ["Effect"] = "Deny", ["Action"] = "sts:GetCallerIdentity", ["Resource"] = "*" },
                new JsonObject { ["Effect"] = "Deny", ["Action"] = "s3:ListAllMyBuckets", ["Resource"] = "*" }),
        };
        var sessionName = FidelityContext.UniqueName("sim2real-behav-sess-");

        var resp = await sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = sessionName,
            Policy = Dumps(sessionPolicy),
        });
        var client = ctx.StsClient(credentials: resp.Credentials);
        var scopedS3 = ctx.S3Client(credentials: resp.Credentials);

        // Control: proves the session policy is enforced at all.
        var s3Error = await StableClientError(
            () => scopedS3.ListBucketsAsync(new ListBucketsRequest()),
            ["InvalidClientTokenId", "InvalidAccessKeyId"]);
        Ensure(
            s3Error == ("AccessDenied", $"User: arn:aws:sts::{account}:assumed-role/{roleName}/{sessionName} is not authorized to perform: s3:ListAllMyBuckets with an explicit deny in a session policy"),
            $"control failed: session policy Deny should block s3:ListAllMyBuckets, got {Py.Repr(s3Error)}");

        var identity = await RetryUntilTokenValid(() => client.GetCallerIdentityAsync(new GetCallerIdentityRequest()));
        Ensure(identity.Arn == $"arn:aws:sts::{account}:assumed-role/{roleName}/{sessionName}", Py.Repr(identity));
    }
}
