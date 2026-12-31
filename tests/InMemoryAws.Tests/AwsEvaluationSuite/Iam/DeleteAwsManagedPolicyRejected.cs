// Translated from behavioral/iam/check_delete_aws_managed_policy_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.delete-aws-managed-policy-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteAwsManagedPolicyRejected
{
    private static readonly JsonNode? Doc = new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "iam:ListUsers", ["Resource"] = "*" }),
    };

    /// <summary>
    /// DeletePolicy removes a customer managed policy but refuses an AWS managed one, which stays readable
    /// with the same default version afterwards. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/access_policies_managed-vs-inline.html
    /// </summary>
    [Test]
    [DisplayName("iam.delete-aws-managed-policy-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-delmgd-");

        var own = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = name,
            PolicyDocument = Dumps(Doc),
            Tags = [new Tag { Key = "sim2real", Value = "delete-aws-managed-policy-rejected" }],
        })).Policy;
        var ownArn = own.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = ownArn }), "NoSuchEntity"));
        Ensure(
            Py.FullMatch($@"arn:[^:]+:iam::{ctx.Account}:policy/{Regex.Escape(name)}", ownArn).Success,
            $"created policy ARN {Py.Repr(ownArn)} is not arn:<partition>:iam::<account>:policy/<name>");

        // Positive control: the same operation deletes a policy this account owns.
        await iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = ownArn });
        var (code, message) = await Gone(iam, ownArn);
        Ensure(
            (code, message) == ("NoSuchEntity", $"Policy {ownArn} was not found."),
            $"reading the deleted customer policy answered {Py.Repr(code)} {Py.Repr(message)}");

        var partition = ownArn.Split(":").ToList()[1];
        var managedArn = $"arn:{partition}:iam::aws:policy/IAMReadOnlyAccess";
        var before = (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = managedArn })).Policy;

        (code, message) = await Refusal(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = managedArn }));
        Ensure(
            (code, message) == ("AccessDenied", "Cannot delete policies outside your own account."),
            $"deleting an AWS managed policy answered {Py.Repr(code)} {Py.Repr(message)}");

        var after = (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = managedArn })).Policy;
        Ensure(after.Arn == managedArn, $"managed policy read back as {Py.Repr(after.Arn)}");
        Ensure(
            after.DefaultVersionId == before.DefaultVersionId,
            $"managed policy default version moved from {Py.Repr(before.DefaultVersionId)} to {Py.Repr(after.DefaultVersionId)}");
    }

    /// <summary>
    /// (code, message) of the error `fn` raises; a call that succeeds raises AssertionError.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"the delete was accepted, expected a refusal: {Py.Repr(result)}");

    /// <summary>
    /// (code, message) of GetPolicy once the deleted policy stops reading back, at most 10 reads.
    /// </summary>
    private static async Task<(string, string)> Gone(AmazonIdentityManagementServiceClient iam, string arn)
    {
        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = arn });
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;
                return (err.ErrorCode, err.Message);
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 8)));
        }

        throw Fail("the deleted customer policy still reads back after 10 reads");
    }
}
