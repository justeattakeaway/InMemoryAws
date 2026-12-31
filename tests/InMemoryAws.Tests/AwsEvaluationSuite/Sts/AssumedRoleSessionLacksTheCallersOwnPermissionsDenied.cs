// Translated from behavioral/sts/check_assumed_role_session_lacks_the_callers_own_permissions_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.assumed-role-session-lacks-the-callers-own-permissions-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumedRoleSessionLacksTheCallersOwnPermissionsDenied
{
    private const string Check = "assumed-role-session-lacks-the-callers-own-permissions-denied";

    // A denial may end with a pointer to the request's authorization details; its region and id are
    // per request, so only that trailing pointer is read back from the answer.
    private static readonly Regex DetailsPointer = new Regex(@"\. Go to https://[a-z0-9-]+\.console\.aws\.amazon\.com/iam/home\?region=[a-z0-9-]+#/authorization-details/(?<id>\w+) for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: \k<id>", RegexOptions.CultureInvariant);

    /// <summary>
    /// A role session can do only what the role's policy grants: iam:GetRole on a role the caller itself
    /// may read is denied to the session until the role's own policy names that role. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/tutorial_cross-account-with-roles.html
    /// </summary>
    [Test]
    [DisplayName("sts.assumed-role-session-lacks-the-callers-own-permissions-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;

        var trust = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = ctx.Account },
                ["Action"] = "sts:AssumeRole",
            }),
        });
        var holder = Py.Head(FidelityContext.UniqueName("sim2real-own-perm-"), 64);
        var holderArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = holder,
            AssumeRolePolicyDocument = trust,
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = holder }), "NoSuchEntity"));
        Ensure(
            Py.FullMatch($@"arn:aws[a-z-]*:iam::{ctx.Account}:role/{Regex.Escape(holder)}", holderArn).Success,
            $"the assumed role's ARN has an unexpected form ({holderArn.Length} chars)");

        var other = Py.Head(FidelityContext.UniqueName("sim2real-own-tgt-"), 64);
        var otherArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = other,
            AssumeRolePolicyDocument = trust,
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = other }), "NoSuchEntity"));

        // The calling identity itself may read the second role.
        var seenByCaller = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = other })).Role;
        Ensure(seenByCaller.Arn == otherArn, $"the caller read back a different role: {Py.Repr(seenByCaller.RoleName)}");

        async Task Grant(params string[] arns)
        {
            await iam.PutRolePolicyAsync(new PutRolePolicyRequest
            {
                RoleName = holder,
                PolicyName = "read-roles",
                PolicyDocument = Dumps(new JsonObject
                {
                    ["Version"] = "2012-10-17",
                    ["Statement"] = new JsonArray(new JsonObject
                    {
                        ["Effect"] = "Allow",
                        ["Action"] = "iam:GetRole",
                        ["Resource"] = ToJson(arns.ToList()),
                    }),
                }),
            });
        }

        await Grant(holderArn);
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = holder, PolicyName = "read-roles" }),
            "NoSuchEntity"));

        var session = "own-perm-probe";
        var issued = await UntilAllowed(
            () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = holderArn, RoleSessionName = session }),
            "AssumeRole on the new role");
        var sessionArn = issued.AssumedRoleUser.Arn;
        var partition = holderArn.Split(":").ToList()[1];
        Ensure(
            sessionArn == $"arn:{partition}:sts::{ctx.Account}:assumed-role/{holder}/{session}",
            $"AssumedRoleUser.Arn names session {Py.Repr(sessionArn.Split("/").ToList()[^1])} of an unexpected role");
        var keys = issued.Credentials;
        var asRole = ctx.IamClient(credentials: keys);

        // Positive control: what the role grants, the session may do.
        var own = await UntilAllowed(() => asRole.GetRoleAsync(new GetRoleRequest { RoleName = holder }), "GetRole on the role itself");
        Ensure(own.Role.Arn == holderArn, $"the session read back role {Py.Repr(own.Role.RoleName)} instead of its own");

        var (code, message) = await Refusal(() => asRole.GetRoleAsync(new GetRoleRequest { RoleName = other }));
        var head = $"User: {sessionArn} is not authorized to perform: iam:GetRole on resource: role {other} because no identity-based policy allows the iam:GetRole action";
        Ensure(
            (code, message) == ("AccessDenied", WithPointer(message, head)),
            $"GetRole on a role only the caller may read answered {Py.Repr(code)}: {Py.Repr(message)}");

        // The caller's own access is untouched by the refusal.
        var again = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = other })).Role;
        Ensure(again.Arn == otherArn, $"the caller now reads role {Py.Repr(again.RoleName)}");

        // Once the role's own policy names the second role, the same session may read it.
        await Grant(holderArn, otherArn);
        var granted = await UntilAllowed(
            () => asRole.GetRoleAsync(new GetRoleRequest { RoleName = other }),
            "GetRole on the second role after the grant");
        Ensure(granted.Role.Arn == otherArn, $"after the grant the session read role {Py.Repr(granted.Role.RoleName)}");
    }

    /// <summary>
    /// `(code, message)` of the error `fn` raises; a success raises instead.
    /// </summary>
    private static async Task<(string, string)> Refusal<T>(Func<Task<T>> fn)
    {
        T answer = default!;
        try
        {
            answer = await fn();
        }
        catch (AmazonServiceException exc)
        {
            return (exc.ErrorCode, exc.Message);
        }

        throw Fail($"expected a refusal, but the call succeeded: {Py.Head($"{answer}", 300)}");
    }

    /// <summary>
    /// `head`, followed by the authorization-details pointer when `message` carries one.
    /// </summary>
    private static string WithPointer(string message, string head)
    {
        var tail = message.StartsWith(head, StringComparison.Ordinal) ? message[head.Length..] : "";
        return Py.FullMatch(DetailsPointer, tail).Success ? head + tail : head;
    }

    /// <summary>
    /// `fn()` once it stops answering AccessDenied, while an IAM change propagates.
    /// </summary>
    private static async Task<T> UntilAllowed<T>(Func<Task<T>> fn, string what)
    {
        string? last = null;

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AccessDenied")
                {
                    throw;
                }

                last = exc.Message;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(1.5 * (attempt + 1), 8.0)));
        }

        throw Fail($"{what} was still AccessDenied after 10 attempts: {Py.Repr(last)}");
    }
}
