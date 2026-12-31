// Translated from behavioral/iam/check_role_lifecycle_crud.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.role-lifecycle-crud</summary>
[Category("AwsEvaluationSuite")]
public sealed class RoleLifecycleCrud
{
    private const string Check = "role-lifecycle-crud";

    private static readonly string TrustPolicyEc2 = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    });

    private static readonly string TrustPolicyLambda = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "lambda.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    });

    /// <summary>
    /// State machine: CreateRole -&gt; active (GetRole/ListRoles reflect it) -&gt; UpdateRole
    /// (description+session duration) -&gt; UpdateRoleDescription (legacy single-field update) -&gt;
    /// UpdateAssumeRolePolicy (trust doc swap) -&gt; DeleteRole -&gt; absent.
    /// </summary>
    [Test]
    [DisplayName("iam.role-lifecycle-crud")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var roleName = FidelityContext.UniqueName("sim2real-behav-role-");
        var path = $"/sim2real/{roleName}/";
        var created = await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = TrustPolicyEc2,
            Description = "initial description",
            Path = path,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        var roleId = created.Role.RoleId;
        ctx.OnCleanup(() => DeleteRoleIfPresent(iam, roleName));

        var got = await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName });
        Ensure(got.Role.RoleId == roleId, $"expected RoleId {Py.Repr(roleId)} on GetRole, got {Py.Repr(got.Role.RoleId)}");
        Ensure(got.Role.Description == "initial description", $"expected initial description, got {Py.Repr(got.Role.Description)}");
        // ListRoles is eventually consistent with respect to a just-created role; wait for it
        // to reflect the create rather than assuming a fixed settle time.
        var names = await PollUntil(() => RoleNames(iam, path), names => names!.Contains(roleName));
        Ensure(names!.Contains(roleName), $"newly created role missing from ListRoles: {Py.Repr(names)}");

        await iam.UpdateRoleAsync(new UpdateRoleRequest { RoleName = roleName, Description = "updated via UpdateRole", MaxSessionDuration = 7200 });
        var got2 = await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName });
        Ensure(
            got2.Role.Description == "updated via UpdateRole",
            $"expected description updated via UpdateRole, got {Py.Repr(got2.Role.Description)}");
        Ensure(got2.Role.MaxSessionDuration == 7200, $"expected MaxSessionDuration 7200, got {Py.Repr(got2.Role.MaxSessionDuration)}");

        await iam.UpdateRoleDescriptionAsync(new UpdateRoleDescriptionRequest
        {
            RoleName = roleName,
            Description = "updated via UpdateRoleDescription",
        });
        var got3 = await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName });
        Ensure(
            got3.Role.Description == "updated via UpdateRoleDescription",
            $"expected description updated via UpdateRoleDescription, got {Py.Repr(got3.Role.Description)}");

        await iam.UpdateAssumeRolePolicyAsync(new UpdateAssumeRolePolicyRequest { RoleName = roleName, PolicyDocument = TrustPolicyLambda });
        var got4 = await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName });
        JsonNode? principal = Document(got4.Role.AssumeRolePolicyDocument)!["Statement"]![0]!["Principal"]!["Service"];
        Ensure(Py.Equal(principal, "lambda.amazonaws.com"), $"expected updated trust principal, got {Py.Str(principal)}");

        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
        var gone = $"The role with name {roleName} cannot be found.";
        var (code, message) = await Err(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity from GetRole on deleted role, got {Py.Repr(code)}");
        Ensure(message == gone, $"GetRole NoSuchEntity message: expected {Py.Repr(gone)}, got {Py.Repr(message)}");

        // A mutation on the dead role must also fail with the same specific not-found code,
        // not merely a read.
        var (mutateCode, mutateMessage) = await Err(() => iam.UpdateRoleDescriptionAsync(new UpdateRoleDescriptionRequest
        {
            RoleName = roleName,
            Description = "post-delete",
        }));
        Ensure(mutateCode == "NoSuchEntity", $"expected NoSuchEntity from UpdateRoleDescription on deleted role, got {Py.Repr(mutateCode)}");
        Ensure(mutateMessage == gone, $"UpdateRoleDescription NoSuchEntity message: expected {Py.Repr(gone)}, got {Py.Repr(mutateMessage)}");

        // ListRoles is eventually consistent with respect to a just-deleted role; wait for it
        // to reflect the delete rather than assuming a fixed settle time.
        var namesAfter = await PollUntil(() => RoleNames(iam, path), names => !names!.Contains(roleName));
        Ensure(!namesAfter!.Contains(roleName), "deleted role still present in ListRoles");
    }

    /// <summary>
    /// The ClientError's (code, message); a successful call fails the refusal claim.
    /// </summary>
    private static Task<(string Code, string Message)> Err<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"the call succeeded where AWS refuses it and returned {Py.Repr(result)}");

    /// <summary>
    /// Teardown: the body deletes the role itself, so only a role it left behind is removed.
    /// </summary>
    private static async Task DeleteRoleIfPresent(AmazonIdentityManagementServiceClient iam, string roleName)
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

    private static async Task<T> PollUntil<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS = 20.0, double intervalS = 2.0)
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

        throw Fail($"condition not met within {timeoutS}s (last={Py.Repr(last)})");
    }

    private static async Task<List<string>?> RoleNames(AmazonIdentityManagementServiceClient iam, string pathPrefix)
    {
        var pages = iam.Paginators.ListRoles(new ListRolesRequest { PathPrefix = pathPrefix }).Responses;

        var found = new List<string>();
        await foreach (var page in pages)
        {
            foreach (var r in (page.Roles ?? []))
            {
                found.Add(r.RoleName);
            }
        }

        return found;
    }
}
