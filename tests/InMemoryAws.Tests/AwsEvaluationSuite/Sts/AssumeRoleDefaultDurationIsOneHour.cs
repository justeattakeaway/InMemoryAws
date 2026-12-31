// Translated from behavioral/sts/check_assume_role_default_duration_is_one_hour.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.assume-role-default-duration-is-one-hour</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleDefaultDurationIsOneHour
{
    /// <summary>
    /// AssumeRole without DurationSeconds issues credentials that authenticate as the assumed role and
    /// expire 3600s after issuance, not at the role's 7200s MaxSessionDuration.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-default-duration-is-one-hour")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var sts = ctx.Sts;

        AmazonSecurityTokenServiceClient SessionClient(Credentials creds)
        {
            return ctx.StsClient(credentials: creds);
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
            // Trust the current account root for the three session actions we exercise.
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
        async Task<(string, string)> CreateAssumableRole(int maxSessionDuration)
        {
            var roleName = FidelityContext.UniqueName("sim2real-behav-sts-role-");
            var resp = await iam.CreateRoleAsync(new CreateRoleRequest
            {
                RoleName = roleName,
                AssumeRolePolicyDocument = Dumps(await DefaultTrustPolicy()),
                MaxSessionDuration = maxSessionDuration,
                Tags = TagsKv(),
            });

            async Task DropRole()
            {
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
            await WaitRoleAssumable(roleArn);
            return (roleName, roleArn);
        }

        async Task<GetCallerIdentityResponse?> IdentityOrNone(AmazonSecurityTokenServiceClient client)
        {
            try
            {
                return await client.GetCallerIdentityAsync(new GetCallerIdentityRequest());
            }
            catch (Exception)
            {
                return null;
            }
        }

        iam = ctx.Iam;

        var (roleName, roleArn) = await CreateAssumableRole(maxSessionDuration: 7200);
        var sessionName = FidelityContext.UniqueName("sim2real-behav-sess-");

        var before = FidelityTime.UtcNow;
        var resp = await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = sessionName });
        var after = FidelityTime.UtcNow;
        var creds = resp.Credentials;
        var assumedArn = resp.AssumedRoleUser.Arn;

        // A brand-new session token can lag propagation by a beat.
        var sessionSts = SessionClient(creds);
        var identity = await PollUntil(
            () => IdentityOrNone(sessionSts),
            v => v is not null,
            timeoutS: 30,
            intervalS: 2.0,
            description: "assumed credentials became usable");
        Ensure(identity!.Arn == assumedArn, $"expected {assumedArn}, got {identity!.Arn}");

        var expiration = At(creds.Expiration);
        Ensure(
            ((before.ToUnixTimeMilliseconds() / 1000.0) + 3600) - 5 <= (expiration.ToUnixTimeMilliseconds() / 1000.0) && (expiration.ToUnixTimeMilliseconds() / 1000.0) <= (after.ToUnixTimeMilliseconds() / 1000.0) + 3600 + 5,
            $"expected an Expiration 3600s past issuance window [{Py.Repr(before)}, {Py.Repr(after)}], got {Py.Repr(expiration)}");
    }
}
