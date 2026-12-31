// Translated from behavioral/iam/check_update_role_signin_duration_with_reset_in_one_request_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.update-role-signin-duration-with-reset-in-one-request-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateRoleSigninDurationWithResetInOneRequestRejected
{
    private const string Check = "update-role-signin-duration-with-reset-in-one-request-rejected";

    private const int Held = 7200;
    private const int Requested = 28800;
    // the reset returns the role to the one-hour value
    private const int AfterReset = 3600;
    private static readonly (string, string) Refusal = ("InvalidInput", "MaxSigninSessionDuration and ResetMaxSigninSessionDuration cannot both be specified.");

    /// <summary>
    /// UpdateRole refuses a sign-in session duration together with its reset and keeps the held value on
    /// GetRole and ListRoles; the reset alone returns it to one hour, a value alone sets it. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/APIReference/API_UpdateRole.html
    /// </summary>
    [Test]
    [DisplayName("iam.update-role-signin-duration-with-reset-in-one-request-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var seg = FidelityContext.UniqueName("sim2real-behav-signin");
        var path = $"/{seg}/";
        var role = $"{seg}-role";

        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            Path = path,
            AssumeRolePolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
                    ["Action"] = "sts:AssumeRole",
                }),
            }),
            MaxSigninSessionDuration = Held,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(CleanupRole(iam, role));
        var held = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = role })).Role.MaxSigninSessionDuration;
        Ensure(held == Held, $"GetRole MaxSigninSessionDuration after create was {Py.Repr(held)}, expected {Held}");

        var got = await Error(() => iam.UpdateRoleAsync(new UpdateRoleRequest
        {
            RoleName = role,
            MaxSigninSessionDuration = Requested,
            ResetMaxSigninSessionDuration = true,
        }));
        Ensure(got == Refusal, $"a value with its reset in one UpdateRole answered {Py.Repr(got)}, expected {Py.Repr(Refusal)}");

        var kept = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = role })).Role.MaxSigninSessionDuration;
        Ensure(kept == Held, $"the refused update changed GetRole MaxSigninSessionDuration to {Py.Repr(kept)}");
        var item = await ListItem(iam, path, role, _ => true);
        Ensure(
            item?.MaxSigninSessionDuration == Held,
            $"after the refused update ListRoles shows MaxSigninSessionDuration {Py.Repr(item?.MaxSigninSessionDuration)}, expected {Held}");

        await iam.UpdateRoleAsync(new UpdateRoleRequest { RoleName = role, ResetMaxSigninSessionDuration = true });
        var cleared = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = role })).Role.MaxSigninSessionDuration;
        Ensure(cleared == AfterReset, $"after the reset GetRole MaxSigninSessionDuration was {Py.Repr(cleared)}, expected {AfterReset}");
        await ListItem(iam, path, role, r => r?.MaxSigninSessionDuration == AfterReset);

        await iam.UpdateRoleAsync(new UpdateRoleRequest { RoleName = role, MaxSigninSessionDuration = Requested });
        var applied = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = role })).Role.MaxSigninSessionDuration;
        Ensure(applied == Requested, $"the same value sent without the reset left GetRole at {Py.Repr(applied)}, expected {Requested}");
        await ListItem(iam, path, role, r => r?.MaxSigninSessionDuration == Requested);
    }

    /// <summary>
    /// `(code, message)` of the refusal `fn` raises; an unexpected success raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the request to be refused, but it succeeded: {Py.Repr(result)}");

    private static Func<Task> CleanupRole(AmazonIdentityManagementServiceClient iam, string name)
    {
        async Task Undo()
        {
            try
            {
                await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        return Undo;
    }

    /// <summary>
    /// The role's ListRoles item under `prefix` once `accept(item)` holds.
    /// </summary>
    private static async Task<Role?> ListItem(AmazonIdentityManagementServiceClient iam, string prefix, string name, Func<Role?, bool> accept, double budgetS = 60.0)
    {
        var deadline = FidelityTime.Monotonic() + budgetS;
        Role? last = null;

        while (true)
        {
            var found = new List<Role?>();
            await foreach (var page in iam.Paginators.ListRoles(new ListRolesRequest { PathPrefix = prefix }).Responses)
            {
                foreach (var r in (page.Roles ?? []))
                {
                    if (r!.RoleName == name)
                    {
                        found.Add(r);
                    }
                }
            }

            if (found.Count > 0)
            {
                last = found[0];

                if (accept(last))
                {
                    return last;
                }
            }

            if (FidelityTime.Monotonic() > deadline)
            {
                throw Fail($"ListRoles did not converge within {budgetS}s; last item {Py.Repr(last)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
