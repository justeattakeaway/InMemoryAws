// Translated from behavioral/iam/check_list_attached_role_policies_returns_the_attached_lambda_managed_policies.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.list-attached-role-policies-returns-the-attached-lambda-managed-policies</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListAttachedRolePoliciesReturnsTheAttachedLambdaManagedPolicies
{
    private const string Check = "list-attached-role-policies-returns-the-attached-lambda-managed-policies";

    private static readonly (string, string, string) Names = ("AWSLambdaBasicExecutionRole", "AWSLambdaKinesisExecutionRole", "AWSLambdaSQSQueueExecutionRole");

    /// <summary>
    /// ListAttachedRolePolicies on a Lambda role returns exactly the AWS managed execution policies
    /// attached to it, each under its partition ARN and name, and drops one once it is detached.
    /// </summary>
    [Test]
    [DisplayName("iam.list-attached-role-policies-returns-the-attached-lambda-managed-policies")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var role = FidelityContext.UniqueName("sim2real-behav-mpol-list-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "lambda.amazonaws.com" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity"));

        Ensure(Py.Equal(await Attached(iam, role), new Dictionary<string, string>()), $"a new role {Py.Repr(role)} lists attached policies");

        var arns = new[] { Names.Item1, Names.Item2, Names.Item3 }.ToDictionary(name => name, name => PolicyArn(roleArn, name));

        foreach (var (name, arn) in (arns.Select(x => (x.Key, x.Value))))
        {
            await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = role, PolicyArn = arn });
            ctx.OnCleanup(Teardown(
                () => iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = role, PolicyArn = arn }),
                "NoSuchEntity"));
        }

        var listed = await Attached(iam, role);
        Dictionary<string, string> expected = (arns.Select(x => (x.Key, x.Value))).ToDictionary(pair => pair.Item2, pair => pair.Item1);
        Ensure(
            Py.Equal(listed, expected),
            $"ListAttachedRolePolicies({Py.Repr(role)}) after attaching {Py.Repr(expected.Keys.Order(StringComparer.Ordinal).ToList())}: {Py.Repr(listed)}");

        var dropped = arns["AWSLambdaSQSQueueExecutionRole"];
        await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = role, PolicyArn = dropped });
        listed = await Attached(iam, role);
        expected.Remove(dropped);
        Ensure(Py.Equal(listed, expected), $"ListAttachedRolePolicies({Py.Repr(role)}) after detaching {Py.Repr(dropped)}: {Py.Repr(listed)}");
    }

    /// <summary>
    /// An AWS managed Lambda execution policy's ARN in the partition of `role_arn`.
    /// </summary>
    private static string PolicyArn(string roleArn, string name)
    {
        return $"arn:{roleArn.Split(":").ToList()[1]}:iam::aws:policy/service-role/{name}";
    }

    /// <summary>
    /// {PolicyArn: PolicyName} across every ListAttachedRolePolicies page of `role`.
    /// </summary>
    private static async Task<Dictionary<string, string>> Attached(AmazonIdentityManagementServiceClient iam, string role)
    {
        var outValue = new Dictionary<string, string>();

        await foreach (var page in iam.Paginators.ListAttachedRolePolicies(new ListAttachedRolePoliciesRequest { RoleName = role }).Responses)
        {
            foreach (var p in (page.AttachedPolicies ?? []))
            {
                outValue[p.PolicyArn] = p.PolicyName;
            }
        }

        return outValue;
    }
}
