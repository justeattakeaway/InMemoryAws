// Translated from behavioral/iam/check_create_role_with_tags.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.create-role-with-tags</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateRoleWithTags
{
    private static readonly string MinimalTrustPolicy = Dumps(new JsonObject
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
    /// CreateRole with Tags parameter; tags are immediately visible via an independent ListRoleTags read,
    /// and the same read returns NoSuchEntity once the role is deleted.
    /// </summary>
    [Test]
    [DisplayName("iam.create-role-with-tags")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        List<Tag> tagSet = [new Tag { Key = "created-with", Value = "tags" }];
        var role = FidelityContext.UniqueName("sim2real-behav-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = MinimalTrustPolicy,
            Path = "/",
            Tags = tagSet,
        });
        ctx.OnCleanup(() => Ignore(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity"));

        var resp = await iam.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = role });
        Dictionary<string, string> tagMap = (resp.Tags ?? []).ToDictionary(t => t.Key, t => t.Value);
        Ensure(
            Py.Equal(tagMap, new Dictionary<string, string> { ["created-with"] = "tags" }),
            $"expected exactly the tags set at creation, got {Py.Repr(tagMap)}");

        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role });
        var (code, message) = await Error(() => iam.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = role }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity after delete, got {code}");
        Ensure(message == $"The role with name {role} cannot be found.", $"ListRoleTags on the deleted role message: {Py.Repr(message)}");
    }

    /// <summary>
    /// Call fn(); return (Error.Code, Error.Message) of the ClientError it must raise.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to fail, but it succeeded with {Py.Repr(result)}");
}
