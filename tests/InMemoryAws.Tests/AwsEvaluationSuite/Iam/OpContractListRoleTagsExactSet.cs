// Translated from behavioral/iam/check_op_contract_list_role_tags_exact_set.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-listRoleTags-exact-set</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractListRoleTagsExactSet
{
    private const string TrustPolicy = "{\"Version\":\"2012-10-17\",\"Statement\":[{\"Effect\":\"Allow\",\"Principal\":{\"Service\":\"ec2.amazonaws.com\"},\"Action\":\"sts:AssumeRole\"}]}";

    /// <summary>
    /// Success path returns exactly the tags the role was created with; a missing role yields
    /// NoSuchEntityException; and a deleted role loses both its tags and its ability to be tagged.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-listRoleTags-exact-set")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var roleName = FidelityContext.UniqueName("sim2real-batch09-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = TrustPolicy,
            Tags = [new Tag { Key = "sim2real-batch", Value = "09" }, new Tag { Key = "team", Value = "iam-checks" }],
        });
        ctx.OnCleanup(() => DeleteRoleIfPresent(iam, roleName));

        var resp = await iam.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = roleName });
        Dictionary<string, string> tagMap = (resp.Tags ?? []).ToDictionary(t => t.Key, t => t.Value);
        Ensure(Py.Equal(tagMap, new Dictionary<string, string> { ["sim2real-batch"] = "09", ["team"] = "iam-checks" }), Py.Repr(tagMap));
        Ensure(resp.IsTruncated!.Value == false, $"expected IsTruncated False, got {Py.Repr(resp.IsTruncated)}");

        // Error boundary: RoleName that never existed.
        var bogusRole = FidelityContext.UniqueName("sim2real-batch09-missing-role-");
        var error = await ClientError(() => iam.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = bogusRole }));
        Ensure(error.ErrorCode == "NoSuchEntity", $"expected NoSuchEntity, got {Py.Repr(error)}");
        var expected = $"The role with name {bogusRole} cannot be found.";
        Ensure(error.Message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(error)}");

        // Delete proves gone: the role that had tags a moment ago now answers NoSuchEntity too, and a
        // mutation on the dead id (TagRole) fails the same way.
        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
        var gone = $"The role with name {roleName} cannot be found.";
        error = await ClientError(() => iam.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = roleName }));
        Ensure(error.ErrorCode == "NoSuchEntity", $"expected NoSuchEntity after delete, got {Py.Repr(error)}");
        Ensure(error.Message == gone, $"expected message {Py.Repr(gone)} after delete, got {Py.Repr(error)}");
        error = await ClientError(() => iam.TagRoleAsync(new TagRoleRequest { RoleName = roleName, Tags = [new Tag { Key = "k", Value = "v" }] }));
        Ensure(error.ErrorCode == "NoSuchEntity", $"expected NoSuchEntity for TagRole on a deleted role, got {Py.Repr(error)}");
        Ensure(error.Message == gone, $"expected message {Py.Repr(gone)} for TagRole on a deleted role, got {Py.Repr(error)}");
    }

    /// <summary>
    /// Call fn(); return its botocore Error dict. An unexpected success raises, so accepting a call AWS
    /// refuses never reads as a mere error-code mismatch.
    /// </summary>
    private static async Task<AmazonServiceException> ClientError<T>(Func<Task<T>> fn)
    {
        T result = default!;
        try
        {
            result = await fn();
        }
        catch (AmazonServiceException exc)
        {
            return exc;
        }

        throw Fail($"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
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
}
