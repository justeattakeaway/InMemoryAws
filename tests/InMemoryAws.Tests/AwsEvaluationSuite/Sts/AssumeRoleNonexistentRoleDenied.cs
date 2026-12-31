// Translated from behavioral/sts/check_assume_role_nonexistent_role_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.assume-role-nonexistent-role-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleNonexistentRoleDenied
{
    /// <summary>
    /// AssumeRole on a well-formed but nonexistent role ARN is refused with AccessDenied (not NoSuchEntity,
    /// so role existence is not leaked), and succeeds once that role exists.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-nonexistent-role-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var sts = ctx.Sts;
        var iam = ctx.Iam;

        // (code, message) of the error `fn` raises; AssertionError when it succeeds.
        static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
            IamFidelity.Error(fn, result => $"expected a refusal, but the call SUCCEEDED: {Py.Repr(result)}");

        async Task<string> AccountId()
        {
            return (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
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

        var accountId = await AccountId();
        var roleName = FidelityContext.UniqueName("sim2real-behav-no-such-role-");
        var roleArn = $"arn:aws:iam::{accountId}:role/{roleName}";

        var callerArn = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;

        var (code, message) = await Refusal(() => sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = FidelityContext.UniqueName("sim2real-behav-sess-"),
        }));
        Ensure(code == "AccessDenied", $"expected AccessDenied for a nonexistent role, got {code}");
        Ensure(message == $"User: {callerArn} is not authorized to perform: sts:AssumeRole on resource: {roleArn}", message);

        // Positive control: a target that denies EVERY AssumeRole would otherwise pass the denial
        // above. Create the exact role the ARN named and require the SAME RoleArn to succeed.
        JsonNode? trustPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{accountId}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trustPolicy),
            Tags = [new IamTag { Key = "sim2real:managed", Value = "true" }, new IamTag { Key = "sim2real:prefix", Value = "sim2real-behav" }],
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

        await WaitRoleAssumable(roleArn);
        var allowed = await sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = FidelityContext.UniqueName("sim2real-behav-sess-"),
        });
        Ensure(allowed.Credentials is not null, Py.Repr(allowed));
        Ensure(!string.IsNullOrEmpty(allowed.Credentials.AccessKeyId), Py.Repr(allowed.Credentials));
    }
}
