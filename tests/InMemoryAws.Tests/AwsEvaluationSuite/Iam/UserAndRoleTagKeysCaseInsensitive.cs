// Translated from behavioral/iam/check_user_and_role_tag_keys_case_insensitive.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.user-and-role-tag-keys-case-insensitive</summary>
[Category("AwsEvaluationSuite")]
public sealed class UserAndRoleTagKeysCaseInsensitive
{
    private static readonly JsonNode? Trust = new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "lambda.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    };

    /// <summary>
    /// User and role tag keys are case-insensitive: a key differing only in case replaces the tag, keeps
    /// one entry under the original key, and UntagRole with any casing removes it. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/id_tags.html
    /// </summary>
    [Test]
    [DisplayName("iam.user-and-role-tag-keys-case-insensitive")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var user = FidelityContext.UniqueName("sim2real-behav-tagcase-u-");
        var role = FidelityContext.UniqueName("sim2real-behav-tagcase-r-");

        await iam.CreateUserAsync(new CreateUserRequest { UserName = user });
        ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }), "NoSuchEntity"));
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = role, AssumeRolePolicyDocument = Dumps(Trust) });
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity"));

        await iam.TagUserAsync(new TagUserRequest { UserName = user, Tags = [new Tag { Key = "Department", Value = "finance" }] });
        await iam.TagUserAsync(new TagUserRequest { UserName = user, Tags = [new Tag { Key = "department", Value = "hr" }] });
        var userTags = ((await iam.ListUserTagsAsync(new ListUserTagsRequest { UserName = user })).Tags ?? []);
        Ensure(userTags.Count == 1, $"Department and department are one key on a user, so one tag must remain: {Py.Repr(userTags)}");
        Ensure(userTags[0].Value == "hr", $"the second TagUser must replace the value: {Py.Repr(userTags)}");

        await iam.TagRoleAsync(new TagRoleRequest { RoleName = role, Tags = [new Tag { Key = "CostCenter", Value = "1234" }] });
        await iam.TagRoleAsync(new TagRoleRequest { RoleName = role, Tags = [new Tag { Key = "COSTCENTER", Value = "5678" }] });
        var roleTags = ((await iam.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = role })).Tags ?? []);
        Ensure(
            (roleTags.Select(t => t.Value).ToList()).SequenceEqual(["5678"]),
            $"CostCenter and COSTCENTER are one key on a role: {Py.Repr(roleTags)}");
        await iam.UntagRoleAsync(new UntagRoleRequest { RoleName = role, TagKeys = ["costcenter"] });
        var after = ((await iam.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = role })).Tags ?? []);
        Ensure(Py.Equal(after, Array.Empty<object>()), $"UntagRole costcenter must remove the CostCenter tag, left {Py.Repr(after)}");
    }
}
