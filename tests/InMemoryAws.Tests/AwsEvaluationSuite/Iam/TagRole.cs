// Translated from behavioral/iam/check_tag_role.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.tag-role</summary>
[Category("AwsEvaluationSuite")]
public sealed class TagRole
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
    /// TagRole -&gt; ListRoleTags returns exactly the tags just set; once the role is deleted, ListRoleTags
    /// on it is NoSuchEntity.
    /// </summary>
    [Test]
    [DisplayName("iam.tag-role")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var role = FidelityContext.UniqueName("sim2real-behav-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = role, AssumeRolePolicyDocument = MinimalTrustPolicy, Path = "/" });
        ctx.OnCleanup(() => DeleteRoleIfPresent(iam, role));
        await iam.TagRoleAsync(new TagRoleRequest
        {
            RoleName = role,
            Tags = [new Tag { Key = "env", Value = "sim2real" }, new Tag { Key = "purpose", Value = "behavioral-test" }],
        });
        var resp = await iam.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = role });
        Dictionary<string, string> tagMap = (resp.Tags ?? []).ToDictionary(t => t.Key, t => t.Value);
        Ensure(
            Py.Equal(tagMap, new Dictionary<string, string> { ["env"] = "sim2real", ["purpose"] = "behavioral-test" }),
            $"expected exactly the two tags just set, got {Py.Repr(tagMap)}");
        Ensure(resp.IsTruncated!.Value == false, $"expected IsTruncated False, got {Py.Repr(resp.IsTruncated)}");

        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role });
        var (code, message) = await Error(() => iam.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = role }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity for ListRoleTags on a deleted role, got {code}");
        var expected = $"The role with name {role} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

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

    /// <summary>
    /// Call fn(); return the (code, message) of the ClientError it raises. A success raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
