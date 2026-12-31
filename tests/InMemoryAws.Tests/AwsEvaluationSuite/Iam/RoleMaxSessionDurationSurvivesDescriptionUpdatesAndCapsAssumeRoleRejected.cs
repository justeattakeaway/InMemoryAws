// Translated from behavioral/iam/check_role_max_session_duration_survives_description_updates_and_caps_assume_role_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.role-max-session-duration-survives-description-updates-and-caps-assume-role-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class RoleMaxSessionDurationSurvivesDescriptionUpdatesAndCapsAssumeRoleRejected
{
    private const string Check = "role-max-session-duration-survives-description-updates-and-caps-assume-role-rejected";

    private const int CeilingS = 7200;

    /// <summary>
    /// A MaxSessionDuration set at CreateRole survives UpdateRole and UpdateRoleDescription calls that omit
    /// it, and caps AssumeRole: exactly that many seconds is granted, one more is refused until the role's
    /// own ceiling is raised.
    /// </summary>
    [Test]
    [DisplayName("iam.role-max-session-duration-survives-description-updates-and-caps-assume-role-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var role = FidelityContext.UniqueName("sim2real-msd-role-");
        var caller = FidelityContext.UniqueName("sim2real-msd-user-");
        var roleArn = $"arn:aws:iam::{ctx.Account}:role/{role}";

        var made = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                    ["Action"] = "sts:AssumeRole",
                }),
            }),
            MaxSessionDuration = CeilingS,
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity"));
        Ensure(made.Arn == roleArn, $"CreateRole returned ARN {Py.Repr(made.Arn)}, expected {Py.Repr(roleArn)}");

        await iam.UpdateRoleAsync(new UpdateRoleRequest { RoleName = role, Description = "first description" });
        await iam.UpdateRoleDescriptionAsync(new UpdateRoleDescriptionRequest { RoleName = role, Description = "second description" });
        var stored = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = role })).Role;
        Ensure(
            (stored.MaxSessionDuration!.Value, stored.Description) == (CeilingS, "second description"),
            $"after description-only updates GetRole reads {Py.Repr((stored.MaxSessionDuration!.Value, stored.Description))}");

        // A user's long-term key, so the sessions below are not chained from another role session.
        await iam.CreateUserAsync(new CreateUserRequest { UserName = caller, Tags = [new IamTag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = caller }), "NoSuchEntity"));
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = caller,
            PolicyName = "assume-one-role",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:AssumeRole", ["Resource"] = roleArn }),
            }),
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = caller, PolicyName = "assume-one-role" }),
            "NoSuchEntity"));
        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = caller })).AccessKey;
        var keyId = key.AccessKeyId;
        ctx.OnCleanup(Teardown(
            () => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = caller, AccessKeyId = keyId }),
            "NoSuchEntity"));
        var sts = ctx.StsClient(credentials: new BasicAWSCredentials(keyId, key.SecretAccessKey));

        await Settled(ctx, () => sts.GetCallerIdentityAsync(new GetCallerIdentityRequest()), "the caller's new access key");
        var granted = await Settled(
            ctx,
            () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "at-ceiling", DurationSeconds = CeilingS }),
            "AssumeRole at the role's MaxSessionDuration",
            streak: 1);
        var length = SessionLength(granted!.Credentials);
        Ensure(CeilingS - 120 <= length && length <= CeilingS + 60, $"a session requested for {CeilingS}s expires in {length:F0}s");

        var over = CeilingS + 1;
        var got = await Rejection(() => sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = "over-ceiling",
            DurationSeconds = over,
        }));
        Ensure(
            got == ("ValidationError", "The requested DurationSeconds exceeds the MaxSessionDuration set for this role."),
            $"AssumeRole one second over the ceiling gave {Py.Repr(got)}");

        await iam.UpdateRoleAsync(new UpdateRoleRequest { RoleName = role, MaxSessionDuration = CeilingS + 3600 });
        var raised = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = role })).Role.MaxSessionDuration!.Value;
        Ensure(raised == CeilingS + 3600, $"after raising the ceiling GetRole reads {Py.Repr(raised)}");

        async Task<AssumeRoleResponse?> OverOnceRaised()
        {
            try
            {
                return await sts.AssumeRoleAsync(new AssumeRoleRequest
                {
                    RoleArn = roleArn,
                    RoleSessionName = "over-ceiling",
                    DurationSeconds = over,
                });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode is not ("ValidationError" or "InvalidClientTokenId"))
                {
                    throw;
                }

                return null;
            }
        }

        var deadline = FidelityTime.Monotonic() + Bounded(ctx, 60);

        AssumeRoleResponse? later = null;
        while (true)
        {
            later = await OverOnceRaised();

            if (later is not null || FidelityTime.Monotonic() >= deadline)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1.5));
        }

        Ensure(later is not null, $"AssumeRole for {over}s stayed refused after the ceiling was raised");
        length = SessionLength(later!.Credentials);
        Ensure(over - 120 <= length && length <= over + 60, $"a session requested for {over}s expires in {length:F0}s");
    }

    /// <summary>
    /// The (code, message) pair `fn` is refused with; an accepted call raises. An unrecognised-key answer
    /// is retried a few times, since it speaks of the key's propagation.
    /// </summary>
    private static async Task<(string, string)> Rejection<T>(Func<Task<T>> fn)
    {
        foreach (var attempt in Enumerable.Range(0, 8))
        {
            T reply = default!;
            try
            {
                reply = await fn();
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;

                if (err.ErrorCode == "InvalidClientTokenId" && attempt < 7)
                {
                    await FidelityTime.Delay(TimeSpan.FromSeconds(1.5));
                    continue;
                }

                return (err.ErrorCode, err.Message);
            }

            throw Fail($"the request should have been refused; it returned {Py.Repr(reply)}");
        }

        throw Fail("unreachable: the last attempt returns or throws");
    }

    private static double Bounded(FidelityContext ctx, double capS)
    {
        double? left = ctx.TimeLeftSeconds;
        return left is null ? capS : Math.Max(1.0, Math.Min(capS, left!.Value - 10.0));
    }

    /// <summary>
    /// `fn()`'s result once it succeeds `streak` times running; a new key or grant can be honoured by one
    /// request and refused by the next while it propagates. Raises at the bound.
    /// </summary>
    private static async Task<T> Settled<T>(FidelityContext ctx, Func<Task<T>> fn, string what, int streak = 3)
    {
        var deadline = FidelityTime.Monotonic() + Bounded(ctx, 90);
        var wait = 1.0;
        var runOf = 0;
        T last = default!;

        while (true)
        {
            try
            {
                last = await fn();
                runOf += 1;

                if (runOf >= streak)
                {
                    return last;
                }

                wait = 1.0;
            }
            catch (AmazonServiceException exc)
            {
                var code = exc.ErrorCode;

                if (code is not ("InvalidClientTokenId" or "AccessDenied"))
                {
                    throw;
                }

                runOf = 0;

                if (FidelityTime.Monotonic() >= deadline)
                {
                    throw new FidelityAssertionException($"{what}: still {Py.Repr(code)} when the wait ran out", exc);
                }

                wait = Math.Min(wait * 1.5, 2.0);
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(wait));
        }
    }

    private static double SessionLength(Credentials creds)
    {
        return (At(creds.Expiration) - FidelityTime.UtcNow).TotalSeconds;
    }
}
