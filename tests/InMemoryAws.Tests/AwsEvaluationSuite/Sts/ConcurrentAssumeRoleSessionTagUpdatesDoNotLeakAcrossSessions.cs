// Translated from behavioral/sts/check_concurrent_assume_role_session_tag_updates_do_not_leak_across_sessions.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;
using StsTag = Amazon.SecurityToken.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.concurrent-assume-role-session-tag-updates-do-not-leak-across-sessions</summary>
[Category("AwsEvaluationSuite")]
public sealed class ConcurrentAssumeRoleSessionTagUpdatesDoNotLeakAcrossSessions
{
    /// <summary>
    /// Concurrent red- and blue-tagged AssumeRole sessions chained into a role whose trust policy requires
    /// aws:PrincipalTag/color=red each get the outcome of their OWN tag: red sessions assume it, blue ones
    /// get AccessDenied.
    /// </summary>
    [Test]
    [DisplayName("sts.concurrent-assume-role-session-tag-updates-do-not-leak-across-sessions")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var accountId = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var r1Name = FidelityContext.UniqueName("sim2real-behav-tagsrc-");
        var r2Name = FidelityContext.UniqueName("sim2real-behav-taggate-");

        JsonNode? r1Trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{accountId}:root" },
                ["Action"] = new JsonArray("sts:AssumeRole", "sts:TagSession"),
            }),
        };
        var r1Arn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = r1Name,
            AssumeRolePolicyDocument = Dumps(r1Trust),
            Tags = [new IamTag { Key = "sim2real:managed", Value = "true" }],
        })).Role.Arn;
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = r1Name }));

        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = r1Name,
            PolicyName = "allow-assume-r2",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:AssumeRole", ["Resource"] = "*" }),
            }),
        });
        ctx.OnCleanup(() => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = r1Name, PolicyName = "allow-assume-r2" }));

        JsonNode? r2Trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = r1Arn },
                ["Action"] = "sts:AssumeRole",
                ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["aws:PrincipalTag/color"] = "red" } },
            }),
        };
        // A just-created role's ARN can take a few seconds to become recognized as a valid
        // principal in another role's trust policy (IAM eventual consistency); retry.
        string? r2Arn = null;
        var createDeadline = FidelityTime.Monotonic() + 30;
        AmazonServiceException? lastExc = null;

        while (FidelityTime.Monotonic() < createDeadline)
        {
            try
            {
                r2Arn = (await iam.CreateRoleAsync(new CreateRoleRequest
                {
                    RoleName = r2Name,
                    AssumeRolePolicyDocument = Dumps(r2Trust),
                    Tags = [new IamTag { Key = "sim2real:managed", Value = "true" }],
                })).Role.Arn;
                break;
            }
            catch (AmazonServiceException exc)
            {
                lastExc = exc;

                if (exc.ErrorCode != "MalformedPolicyDocument")
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(3));
            }
        }

        Ensure(r2Arn is not null, $"could not create role referencing r1 as principal: {lastExc?.Message}");
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = r2Name }));

        async Task<JsonNode?> Chain(string tagValue)
        {
            var sessionName = Py.Head(FidelityContext.UniqueName("s1-"), 64);

            AssumeRoleResponse outer = default!;
            try
            {
                outer = await sts.AssumeRoleAsync(new AssumeRoleRequest
                {
                    RoleArn = r1Arn,
                    RoleSessionName = sessionName,
                    Tags = [new StsTag { Key = "color", Value = tagValue }],
                });
            }
            catch (AmazonServiceException exc)
            {
                return new JsonObject { ["outer_ok"] = false, ["outer_error"] = exc.ErrorCode, ["inner_ok"] = null, ["inner_error"] = null };
            }

            var innerClient = ClientFromCreds(ctx, outer.Credentials);

            try
            {
                await innerClient.AssumeRoleAsync(new AssumeRoleRequest
                {
                    RoleArn = r2Arn,
                    RoleSessionName = Py.Head(FidelityContext.UniqueName("s2-"), 64),
                });
                return new JsonObject { ["outer_ok"] = true, ["outer_error"] = null, ["inner_ok"] = true, ["inner_error"] = null };
            }
            catch (AmazonServiceException exc)
            {
                return new JsonObject
                {
                    ["outer_ok"] = true,
                    ["outer_error"] = null,
                    ["inner_ok"] = false,
                    ["inner_error"] = exc.ErrorCode,
                    ["inner_message"] = exc.Message,
                    ["outer_arn"] = outer.AssumedRoleUser.Arn,
                };
            }
        }

        // Trust-policy propagation is inconsistent across backend nodes for a few seconds after the
        // first success, so require several back-to-back successful chains before racing.
        var stabilityTarget = 3;
        var deadline = FidelityTime.Monotonic() + 90;
        JsonNode? warm = null;
        var consecutive = 0;

        while (FidelityTime.Monotonic() < deadline && consecutive < stabilityTarget)
        {
            warm = await Chain("red");

            if (Truthy(warm!["outer_ok"]) && Truthy(warm!["inner_ok"]))
            {
                consecutive += 1;
            }
            else
            {
                consecutive = 0;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(
            warm is not null && consecutive >= stabilityTarget,
            $"tag-gated chain never became stably usable ({consecutive}/{stabilityTarget} consecutive successes): {Py.Str(warm)}");

        List<string> tasks = ["red", "blue", "red", "blue", "red", "blue"];
        JsonNode?[] results;
        using (ctx.Concurrently())
        {
            results = await Task.WhenAll(tasks.Select(task => FidelityTime.Run(() => Chain(task))));
        }

        foreach (var (tagValue, result) in tasks.Zip(results))
        {
            Ensure((bool?)result!["outer_ok"] == true, $"AssumeRole on the tag-source role failed: {Py.Str(result)}");

            if (tagValue == "red")
            {
                Ensure((bool?)result!["inner_ok"] == true, $"red-tagged session was wrongly denied: {Py.Str(result)}");
            }
            else
            {
                Ensure((bool?)result!["inner_ok"] == false, $"blue-tagged session leaked the red grant: {Py.Str(result)}");
                Ensure(
                    (string?)result!["inner_error"] == "AccessDenied",
                    $"expected AccessDenied for a blue-tagged session, got {Py.Repr(result!["inner_error"])}");
                Ensure(
                    (string?)result!["inner_message"] == $"User: {(string?)result!["outer_arn"]} is not authorized to perform: sts:AssumeRole on resource: {r2Arn}",
                    Py.Repr(result));
            }
        }
    }

    private static AmazonSecurityTokenServiceClient ClientFromCreds(FidelityContext ctx, Credentials creds)
    {
        return ctx.StsClient(credentials: creds);
    }
}
