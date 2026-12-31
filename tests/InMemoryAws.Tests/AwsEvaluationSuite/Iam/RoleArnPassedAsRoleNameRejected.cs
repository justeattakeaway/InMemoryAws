// Translated from behavioral/iam/check_role_arn_passed_as_role_name_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.role-arn-passed-as-role-name-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class RoleArnPassedAsRoleNameRejected
{
    private const string Check = "role-arn-passed-as-role-name-rejected";

    private static readonly string Trust = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    });

    private const string PatternMsg = "The specified value for roleName is invalid. It must contain only alphanumeric characters and/or the following: +=,.@_-";

    /// <summary>
    /// A role's own ARN passed as RoleName to GetRole, UpdateRole and DeleteRole is refused by the name
    /// pattern and changes nothing; the same calls given the role's name then succeed.
    /// </summary>
    [Test]
    [DisplayName("iam.role-arn-passed-as-role-name-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var path = $"/{FidelityContext.UniqueName("s2r")}/";
        var name = FidelityContext.UniqueName("sim2real-ra-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            Path = path,
            AssumeRolePolicyDocument = Trust,
            Description = "original",
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name }), "NoSuchEntity"));

        var arn = await ListedArn(iam, path, name);
        Ensure((await iam.GetRoleAsync(new GetRoleRequest { RoleName = name })).Role.Arn == arn, "GetRole and ListRoles disagree on Arn");

        var refused = new Dictionary<string, (string Code, string Message)>
        {
            ["GetRole"] = await Refusal(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = arn })),
            ["UpdateRole"] = await Refusal(() => iam.UpdateRoleAsync(new UpdateRoleRequest { RoleName = arn, Description = "changed" })),
            ["DeleteRole"] = await Refusal(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = arn })),
        };

        foreach (var (op, answer) in refused)
        {
            Ensure(answer.Code == "ValidationError", $"{op} given the role ARN answered {Py.Repr(answer.Code)}: {Py.Repr(answer.Message)}");
            Ensure(answer.Message == PatternMsg, $"{op} given the role ARN answered the message {Py.Repr(answer.Message)}");
        }

        var role = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = name })).Role;
        Ensure(role.Description == "original", $"the refused UpdateRole changed Description to {Py.Repr(role.Description)}");
        Ensure(await ListedArn(iam, path, name) == arn, "the role left ListRoles after a refused delete");

        await iam.UpdateRoleAsync(new UpdateRoleRequest { RoleName = name, Description = "changed" });
        var after = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = name })).Role.Description;
        Ensure(after == "changed", $"UpdateRole by name left Description {Py.Repr(after)}");

        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name });
        var (code, msg) = await Refusal(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = name }));
        Ensure(code == "NoSuchEntity", $"GetRole after DeleteRole by name answered {Py.Repr(code)}: {Py.Repr(msg)}");
        Ensure(
            msg.Contains(name, StringComparison.Ordinal) && msg.Contains("cannot be found", StringComparison.Ordinal),
            $"GetRole after DeleteRole by name answered the message {Py.Repr(msg)}");
        (code, msg) = await Refusal(() => iam.UpdateRoleAsync(new UpdateRoleRequest { RoleName = name, Description = "after delete" }));
        Ensure(code == "NoSuchEntity", $"UpdateRole after DeleteRole by name answered {Py.Repr(code)}: {Py.Repr(msg)}");

        var completed = true;
        foreach (var attempt in Enumerable.Range(0, 10))
        {
            var pages = iam.Paginators.ListRoles(new ListRolesRequest { PathPrefix = path }).Responses;

            var found = new HashSet<string>();
            await foreach (var page in pages)
            {
                foreach (var r in (page.Roles ?? []))
                {
                    found.Add(r.RoleName);
                }
            }

            if (!found.Contains(name))
            {
                completed = false;
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(2.0, 0.5 * (attempt + 1))));
        }

        if (completed)
        {
            throw Fail("ListRoles under the check's path still lists the deleted role");
        }
    }

    /// <summary>
    /// The (Code, Message) `fn` raises; an unexpected success raises, naming what came back.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be refused, but it succeeded: {Py.Repr(result)}");

    /// <summary>
    /// The Arn ListRoles publishes for `name` under `path`, polled until it is listed.
    /// </summary>
    private static async Task<string> ListedArn(AmazonIdentityManagementServiceClient iam, string path, string name)
    {
        foreach (var attempt in Enumerable.Range(0, 10))
        {
            var pages = iam.Paginators.ListRoles(new ListRolesRequest { PathPrefix = path }).Responses;

            var arns = new Dictionary<string, string>();
            await foreach (var page in pages)
            {
                foreach (var r in (page.Roles ?? []))
                {
                    arns[r.RoleName] = r.Arn;
                }
            }

            if (arns.ContainsKey(name))
            {
                return arns[name];
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(2.0, 0.5 * (attempt + 1))));
        }

        throw Fail($"ListRoles under the check's path never listed {Py.Repr(name)}");
    }
}
