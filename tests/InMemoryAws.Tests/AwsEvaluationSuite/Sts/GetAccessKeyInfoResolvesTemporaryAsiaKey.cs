// Translated from behavioral/sts/check_get_access_key_info_resolves_temporary_asia_key.py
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

/// <summary>sts.get-access-key-info-resolves-temporary-asia-key</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetAccessKeyInfoResolvesTemporaryAsiaKey
{
    /// <summary>
    /// GetAccessKeyInfo resolves an AssumeRole-issued ASIA access key id to the caller's account, because
    /// the account is encoded in the key id itself, not only in persisted IAM keys.
    /// </summary>
    [Test]
    [DisplayName("sts.get-access-key-info-resolves-temporary-asia-key")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var sts = ctx.Sts;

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

        iam = ctx.Iam;

        var account = await AccountId();
        var (roleName, roleArn) = await CreateAssumableRole();
        var resp = await sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = FidelityContext.UniqueName("sim2real-behav-sess-"),
        });
        var tempKeyId = resp.Credentials.AccessKeyId;
        Ensure(
            tempKeyId.StartsWith("ASIA", StringComparison.Ordinal),
            $"expected an ASIA-prefixed temporary access key from AssumeRole, got prefix {Py.Repr(Py.Head(tempKeyId, 4))}");

        var info = await sts.GetAccessKeyInfoAsync(new GetAccessKeyInfoRequest { AccessKeyId = tempKeyId });
        Ensure(info.Account == account, $"expected GetAccessKeyInfo({tempKeyId}) to resolve to account {account}, got {Py.Repr(info)}");
    }
}
