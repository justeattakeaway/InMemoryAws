// Translated from behavioral/iam/check_role_session_duration_and_description_bounds_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.role-session-duration-and-description-bounds-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class RoleSessionDurationAndDescriptionBoundsRejected
{
    // A field, not a literal: the SDK's analyzer refuses the literal.
    private static readonly int RefusedMaxSessionDuration = MaxSession + 1;

    // A field, not a literal: the SDK's analyzer misreads the pattern a path must match.
    private static readonly string RolePath = "/sim2real-behav/";

    private const string Check = "role-session-duration-and-description-bounds-rejected";

    private static readonly string MinimalTrustPolicy = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    });

    // Contract limits from the service model, not adjustable account quotas:
    // roleMaxSessionDurationType : integer, range 3600..43200
    // roleDescriptionType        : string,  length 0..1000
    private const int MinSession = 3600;
    private const int MaxSession = 43200;
    // documented default when MaxSessionDuration is omitted
    private const int DefaultSession = 3600;
    private const int MaxDescription = 1000;

    // IAM refuses every out-of-range value server-side with ValidationError and a message naming the
    // member and the violated constraint. The whole message is asserted because "ValidationError" alone
    // is IAM's answer to many unrelated conditions.
    private const string MsgUnderMin = "1 validation error detected: Value at 'maxSessionDuration' failed to satisfy constraint: Member must have value greater than or equal to 3600";
    private const string MsgOverMax = "1 validation error detected: Value at 'maxSessionDuration' failed to satisfy constraint: Member must have value less than or equal to 43200";
    private const string MsgDescTooLong = "1 validation error detected: Value at 'description' failed to satisfy constraint: Member must have length less than or equal to 1000";

    /// <summary>
    /// MaxSessionDuration defaults to 3600, accepts 3600 and 43200, and rejects 3599, 43201 and 0 (and
    /// 43201 on CreateRole) with exact ValidationError messages, leaving stored state unchanged;
    /// Description accepts 1000 characters and rejects 1001. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/APIReference/API_UpdateRole.html
    /// </summary>
    [Test]
    [DisplayName("iam.role-session-duration-and-description-bounds-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var role = FidelityContext.UniqueName("sim2real-behav-role-");

        // --- Omitted MaxSessionDuration must default to 3600 as OBSERVED BY GetRole and ListRoles.
        // MaxSessionDuration is an optional member of CreateRole's Role, so whether the create
        // response carries it is not graded here.
        var created = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = MinimalTrustPolicy,
            Path = RolePath,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).Role;
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }));
        Ensure(
            Py.Equal((created.Tags ?? []), new List<Tag> { new Tag { Key = "sim2real", Value = Check } }),
            $"CreateRole must echo back the Tags it was given verbatim, got {Py.Repr((created.Tags ?? []))}");

        async Task<(int, string)> Stored()
        {
            var got = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = role })).Role;
            return (got.MaxSessionDuration!.Value, got.Description);
        }

        var (readDuration, _) = await Stored();
        Ensure(
            readDuration == DefaultSession,
            $"a role created without MaxSessionDuration must read back as the documented {DefaultSession}s from GetRole, got {Py.Repr(readDuration)}");

        var listed = new List<Role>();
        await foreach (var page in iam.Paginators.ListRoles(new ListRolesRequest { PathPrefix = "/sim2real-behav/" }).Responses)
        {
            foreach (var r in (page.Roles ?? []))
            {
                if (r.RoleName == role)
                {
                    listed.Add(r);
                }
            }
        }

        Ensure(listed.Count == 1, $"the new role must appear exactly once in ListRoles, got {Py.Repr(listed)}");
        Ensure(
            listed[0].MaxSessionDuration == DefaultSession,
            $"ListRoles materialises the same default as GetRole, got {Py.Repr(listed[0].MaxSessionDuration)}");

        // --- Accepted: exactly the minimum, then exactly the maximum.
        int duration = 0;
        foreach (var legal in new[] { MinSession, MaxSession })
        {
            await iam.UpdateRoleAsync(new UpdateRoleRequest { RoleName = role, MaxSessionDuration = legal });
            (duration, _) = await Stored();
            Ensure(
                duration == legal,
                $"MaxSessionDuration={legal} is the documented boundary and must be accepted and echoed by GetRole, got {Py.Repr(duration)}");
        }

        // The role now sits at MAX_SESSION; every rejection below must leave it there.
        var (baselineDuration, _) = await Stored();
        Ensure(
            baselineDuration == MaxSession,
            $"role must sit at the MAX_SESSION boundary ({MaxSession}) after the loop above accepted it, got {Py.Repr(baselineDuration)}");

        // --- Rejected: one second under the minimum, one second over the maximum, and zero.
        // These go through the unvalidated client so the request actually reaches the service; see
        // _unvalidated_client for why. Each message is asserted, and the under- and over-bound
        // messages differ, so one catch-all range error fails here.
        var raw = UnvalidatedClient(ctx);

        string msg = "";
        string code = "";
        foreach (var (illegal, expectedMsg) in new[] { (MinSession - 1, MsgUnderMin), (MaxSession + 1, MsgOverMax), (0, MsgUnderMin) })
        {
            (code, msg) = await Err(() => raw.UpdateRoleAsync(new UpdateRoleRequest { RoleName = role, MaxSessionDuration = illegal }));
            Ensure(
                code == "ValidationError",
                $"MaxSessionDuration={illegal} is outside the documented {MinSession}..{MaxSession} range and must be ValidationError, got {Py.Repr(code)}");
            Ensure(
                msg == expectedMsg,
                $"the refusal of MaxSessionDuration={illegal} must name the member and the bound it violated ({Py.Repr(expectedMsg)}); got {Py.Repr(msg)}");
            (duration, _) = await Stored();
            Ensure(
                duration == baselineDuration,
                $"the rejected UpdateRole(MaxSessionDuration={illegal}) must not mutate the role; stored value went from {baselineDuration} to {duration}");
        }

        // --- The same bound is enforced on CreateRole, not just UpdateRole.
        var overRole = FidelityContext.UniqueName("sim2real-behav-role-over-");
        (code, msg) = await Err(() => raw.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = overRole,
            AssumeRolePolicyDocument = MinimalTrustPolicy,
            MaxSessionDuration = RefusedMaxSessionDuration,
        }));
        Ensure(code == "ValidationError", $"CreateRole with MaxSessionDuration={MaxSession + 1} must be ValidationError, got {Py.Repr(code)}");
        Ensure(
            msg == MsgOverMax,
            $"CreateRole must refuse the over-range duration with the same member-and-bound message as UpdateRole ({Py.Repr(MsgOverMax)}); got {Py.Repr(msg)}");
        var gone = ("NoSuchEntity", $"The role with name {overRole} cannot be found.");
        Ensure(
            await Err(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = overRole })) == gone,
            $"the rejected CreateRole must not have created {Py.Repr(overRole)}");

        // --- Accepted: a Description at exactly the maximum length.
        var maxDesc = new string('d', MaxDescription);
        await iam.UpdateRoleAsync(new UpdateRoleRequest { RoleName = role, Description = maxDesc });
        (duration, var description) = await Stored();
        Ensure(
            description == maxDesc,
            $"a {MaxDescription}-character Description is legal and must round-trip verbatim; got length {(description ?? "").Length}");

        // --- Rejected: one character over. The stored description must survive intact.
        // Unlike the numeric range, roleDescriptionType's length bound is NOT enforced
        // client-side by botocore, so the ordinary harness client is enough to reach the service here.
        (code, msg) = await Err(() => iam.UpdateRoleAsync(new UpdateRoleRequest
        {
            RoleName = role,
            Description = new string('d', MaxDescription + 1),
        }));
        Ensure(
            code == "ValidationError",
            $"a {MaxDescription + 1}-character Description exceeds roleDescriptionType and must be ValidationError, got {Py.Repr(code)}");
        Ensure(
            msg == MsgDescTooLong,
            $"the refusal must name 'description' and its length bound ({Py.Repr(MsgDescTooLong)}), which is what distinguishes it from the duration refusals above; got {Py.Repr(msg)}");
        var (durationAfter, descriptionAfter) = await Stored();
        Ensure(
            descriptionAfter == maxDesc,
            $"the rejected UpdateRole must leave the previous Description in place; got length {(descriptionAfter ?? "").Length}");
        Ensure(
            durationAfter == baselineDuration,
            $"the rejected Description update must not have touched MaxSessionDuration either; got {Py.Repr(durationAfter)}");

        // --- Control: a legal update of BOTH fields still lands after all the rejections.
        await iam.UpdateRoleAsync(new UpdateRoleRequest { RoleName = role, MaxSessionDuration = 7200, Description = "sim2real-behav ok" });
        var (durationFinal, descriptionFinal) = await Stored();
        Ensure(
            (durationFinal, descriptionFinal) == (7200, "sim2real-behav ok"),
            $"a legal UpdateRole must still be applied after the rejection legs, got {Py.Repr((durationFinal, descriptionFinal))}");
    }

    /// <summary>
    /// Call fn(); return (Code, Message) of the ClientError. A successful call raises.
    /// </summary>
    private static Task<(string Code, string Message)> Err<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"the call succeeded where AWS refuses it and returned {Py.Repr(result)}");

    /// <summary>
    /// An IAM client with client-side parameter validation off: botocore enforces the model's
    /// MaxSessionDuration range locally, so only an unvalidated request reaches the service.
    /// </summary>
    private static AmazonIdentityManagementServiceClient UnvalidatedClient(FidelityContext ctx)
    {
        return ctx.IamClient(maxAttempts: 1);
    }
}
