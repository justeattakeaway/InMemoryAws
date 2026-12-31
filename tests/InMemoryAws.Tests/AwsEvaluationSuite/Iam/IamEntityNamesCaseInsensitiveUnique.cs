// Translated from behavioral/iam/check_iam_entity_names_case_insensitive_unique.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.iam-entity-names-case-insensitive-unique</summary>
[Category("AwsEvaluationSuite")]
public sealed class IamEntityNamesCaseInsensitiveUnique
{
    private static readonly string Trust = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "lambda.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    });
    private static readonly string Policy = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListBucket", ["Resource"] = "*" }),
    });

    /// <summary>
    /// User, role, group, managed policy and instance profile names are unique case-insensitively: a create
    /// differing only in case fails with EntityAlreadyExists and the exact message naming the requested
    /// spelling, Get by that spelling returns the original name and id, and the listing holds only it.
    /// </summary>
    [Test]
    [DisplayName("iam.iam-entity-names-case-insensitive-unique")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var tail = Py.Head(Guid.NewGuid().ToString("N"), 10);
        var name = $"sim2real-behav-ci-Mixed{tail}";
        var swapped = $"sim2real-behav-ci-mIXED{tail.ToUpperInvariant()}";
        Ensure(name != swapped && name.ToLowerInvariant() == swapped.ToLowerInvariant(), Py.Repr((name, swapped)));
        var path = $"/{FidelityContext.UniqueName("sim2real-behav-ci-")}/";

        // --- user ---
        var userId = (await iam.CreateUserAsync(new CreateUserRequest { UserName = name, Path = path })).User.UserId;
        ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = name }), "NoSuchEntity"));
        var (code, msg) = await Refused(
            ctx,
            () => iam.CreateUserAsync(new CreateUserRequest { UserName = swapped, Path = path }),
            () => iam.DeleteUserAsync(new DeleteUserRequest { UserName = swapped }));
        Ensure(code == "EntityAlreadyExists", $"CreateUser with a case-swapped name gave {Py.Repr(code)}");
        Ensure(msg == $"User with name {swapped} already exists.", $"CreateUser message was {Py.Repr(msg)}");
        var got = (await iam.GetUserAsync(new GetUserRequest { UserName = swapped })).User;
        Ensure(
            (got.UserName, got.UserId) == (name, userId),
            $"GetUser by the swapped name returned name {Py.Repr(got.UserName)} and {(got.UserId == userId ? "the same" : "a different")} id; expected the original");

        var users = new List<string>();
        await foreach (var p in iam.Paginators.ListUsers(new ListUsersRequest { PathPrefix = path }).Responses)
        {
            foreach (var u in (p.Users ?? []))
            {
                users.Add(u.UserName);
            }
        }

        Ensure(users.SequenceEqual([name]), $"ListUsers under the check's path returned {Py.Repr(users)}, expected only the original");

        // --- role ---
        var roleId = (await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = name, Path = path, AssumeRolePolicyDocument = Trust })).Role.RoleId;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name }), "NoSuchEntity"));
        (code, msg) = await Refused(
            ctx,
            () => iam.CreateRoleAsync(new CreateRoleRequest { RoleName = swapped, Path = path, AssumeRolePolicyDocument = Trust }),
            () => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = swapped }));
        Ensure(code == "EntityAlreadyExists", $"CreateRole with a case-swapped name gave {Py.Repr(code)}");
        Ensure(msg == $"Role with name {swapped} already exists.", $"CreateRole message was {Py.Repr(msg)}");
        var gotRole = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = swapped })).Role;
        Ensure(
            (gotRole.RoleName, gotRole.RoleId) == (name, roleId),
            $"GetRole by the swapped name returned name {Py.Repr(gotRole.RoleName)} and {(gotRole.RoleId == roleId ? "the same" : "a different")} id; expected the original");

        var roles = new List<string>();
        await foreach (var p in iam.Paginators.ListRoles(new ListRolesRequest { PathPrefix = path }).Responses)
        {
            foreach (var r in (p.Roles ?? []))
            {
                roles.Add(r.RoleName);
            }
        }

        Ensure(roles.SequenceEqual([name]), $"ListRoles under the check's path returned {Py.Repr(roles)}, expected only the original");

        // --- group ---
        var groupId = (await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = name, Path = path })).Group.GroupId;
        ctx.OnCleanup(Teardown(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = name }), "NoSuchEntity"));
        (code, msg) = await Refused(
            ctx,
            () => iam.CreateGroupAsync(new CreateGroupRequest { GroupName = swapped, Path = path }),
            () => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = swapped }));
        Ensure(code == "EntityAlreadyExists", $"CreateGroup with a case-swapped name gave {Py.Repr(code)}");
        Ensure(msg == $"Group with name {swapped} already exists.", $"CreateGroup message was {Py.Repr(msg)}");
        var gotGroup = (await iam.GetGroupAsync(new GetGroupRequest { GroupName = swapped })).Group;
        Ensure(
            (gotGroup.GroupName, gotGroup.GroupId) == (name, groupId),
            $"GetGroup by the swapped name returned name {Py.Repr(gotGroup.GroupName)} and {(gotGroup.GroupId == groupId ? "the same" : "a different")} id; expected the original");

        var groups = new List<string>();
        await foreach (var p in iam.Paginators.ListGroups(new ListGroupsRequest { PathPrefix = path }).Responses)
        {
            foreach (var g in (p.Groups ?? []))
            {
                groups.Add(g.GroupName);
            }
        }

        Ensure(groups.SequenceEqual([name]), $"ListGroups under the check's path returned {Py.Repr(groups)}, expected only the original");

        // --- customer managed policy ---
        var policy = (await iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = name, Path = path, PolicyDocument = Policy })).Policy;
        var policyArn = policy.Arn;
        var policyId = policy.PolicyId;
        ctx.OnCleanup(Teardown(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArn }), "NoSuchEntity"));
        var swappedArn = $"arn:aws:iam::{ctx.Account}:policy{path}{swapped}";
        (code, msg) = await Refused(
            ctx,
            () => iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = swapped, Path = path, PolicyDocument = Policy }),
            () => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = swappedArn }));
        Ensure(code == "EntityAlreadyExists", $"CreatePolicy with a case-swapped name gave {Py.Repr(code)}");
        Ensure(msg == $"A policy called {swapped} already exists. Duplicate names are not allowed.", $"CreatePolicy message was {Py.Repr(msg)}");
        var gotPolicy = (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = swappedArn })).Policy;
        Ensure(
            (gotPolicy.PolicyName, gotPolicy.PolicyId) == (name, policyId),
            $"GetPolicy by the swapped ARN returned name {Py.Repr(gotPolicy.PolicyName)} and {(gotPolicy.PolicyId == policyId ? "the same" : "a different")} id; expected the original");

        var policies = new List<string>();
        await foreach (var p in iam.Paginators.ListPolicies(new ListPoliciesRequest { Scope = "Local", PathPrefix = path }).Responses)
        {
            foreach (var q in (p.Policies ?? []))
            {
                policies.Add(q.PolicyName);
            }
        }

        Ensure(policies.SequenceEqual([name]), $"ListPolicies under the check's path returned {Py.Repr(policies)}, expected only the original");

        // --- instance profile ---
        var profileId = (await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest { InstanceProfileName = name, Path = path })).InstanceProfile.InstanceProfileId;
        ctx.OnCleanup(Teardown(
            () => iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = name }),
            "NoSuchEntity"));
        (code, msg) = await Refused(
            ctx,
            () => iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest { InstanceProfileName = swapped, Path = path }),
            () => iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = swapped }));
        Ensure(code == "EntityAlreadyExists", $"CreateInstanceProfile with a case-swapped name gave {Py.Repr(code)}");
        Ensure(msg == $"Instance Profile {swapped} already exists.", $"CreateInstanceProfile message was {Py.Repr(msg)}");
        var gotProfile = (await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = swapped })).InstanceProfile;
        Ensure(
            (gotProfile.InstanceProfileName, gotProfile.InstanceProfileId) == (name, profileId),
            $"GetInstanceProfile by the swapped name returned name {Py.Repr(gotProfile.InstanceProfileName)} and {(gotProfile.InstanceProfileId == profileId ? "the same" : "a different")} id; expected the original");

        var profiles = new List<string>();
        await foreach (var p in iam.Paginators.ListInstanceProfiles(new ListInstanceProfilesRequest { PathPrefix = path }).Responses)
        {
            foreach (var i in (p.InstanceProfiles ?? []))
            {
                profiles.Add(i.InstanceProfileName);
            }
        }

        Ensure(
            profiles.SequenceEqual([name]),
            $"ListInstanceProfiles under the check's path returned {Py.Repr(profiles)}, expected only the original");
    }

    /// <summary>
    /// The (code, message) `fn` is refused with. An unexpected success registers `undo` for the entity it
    /// wrongly created, then raises naming what came back.
    /// </summary>
    private static async Task<(string, string)> Refused<T, T2>(FidelityContext ctx, Func<Task<T>> fn, Func<Task<T2>> undo)
    {
        T result = default!;
        try
        {
            result = await fn();
        }
        catch (AmazonServiceException exc)
        {
            var err = exc;
            return (err.ErrorCode, err.Message);
        }

        ctx.OnCleanup(Teardown(undo, "NoSuchEntity"));
        throw Fail($"expected the case-swapped duplicate to be refused, but it succeeded: {Py.Repr(result)}");
    }
}
