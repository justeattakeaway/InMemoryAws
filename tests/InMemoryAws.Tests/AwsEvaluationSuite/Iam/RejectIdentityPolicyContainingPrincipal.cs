// Translated from behavioral/iam/check_reject_identity_policy_containing_principal.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.reject-identity-policy-containing-principal</summary>
[Category("AwsEvaluationSuite")]
public sealed class RejectIdentityPolicyContainingPrincipal
{
    /// <summary>
    /// Identity-based (managed) policies may NOT contain a Principal element - that is only legal in
    /// resource/trust policies. Accepting it would grant a materially different, broader policy than the
    /// caller wrote.
    /// </summary>
    [Test]
    [DisplayName("iam.reject-identity-policy-containing-principal")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var doc = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = "*" },
                ["Action"] = "s3:GetObject",
                ["Resource"] = "*",
            }),
        });

        // Positive control: prove CreatePolicy otherwise works on this target
        // before trusting a rejection from it. Without this, a target that
        // rejects every CreatePolicy call would score identically to one that
        // specifically rejects a Principal in an identity policy.
        var controlDoc = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:GetObject", ["Resource"] = "*" }),
        });
        var controlName = FidelityContext.UniqueName("sim2real-behav-iam-principal-control-");
        var controlArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = controlName, PolicyDocument = controlDoc })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = controlArn }));
        Ensure(
            (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = controlArn })).Policy.DefaultVersionId == "v1",
            "positive control: a Principal-free identity policy must be creatable before trusting a rejection of one that has a Principal");

        var policyName = FidelityContext.UniqueName("sim2real-behav-iam-principal-policy-");
        // Nothing is expected to be created, but a target that WRONGLY accepts the
        // document would otherwise leak a managed policy into the account.
        ctx.OnCleanup(() => DeleteLocalPolicyByName(iam, policyName));

        var (code, message) = await ErrorCode(() => iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = policyName, PolicyDocument = doc }));
        Ensure(code == "MalformedPolicyDocument", $"expected MalformedPolicyDocument for Principal in an identity policy, got {code}");
        var expected = "Policy document should not specify a principal.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        // Confirm no policy was persisted despite the rejection.
        var names = ((await iam.ListPoliciesAsync(new ListPoliciesRequest { Scope = "Local" })).Policies ?? []).Select(p => p.PolicyName).ToList();
        Ensure(!names.Contains(policyName), $"rejected policy {Py.Repr(policyName)} must not appear in ListPolicies, got names={Py.Repr(names)}");
    }

    /// <summary>
    /// Call fn(); return its (error code, error message). An unexpected SUCCESS raises: a target accepting
    /// what real AWS refuses must not read as a mere code mismatch.
    /// </summary>
    private static Task<(string Code, string Message)> ErrorCode<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");

    private static async Task DeleteLocalPolicyByName(AmazonIdentityManagementServiceClient iam, string policyName)
    {
        await foreach (var page in iam.Paginators.ListPolicies(new ListPoliciesRequest { Scope = "Local" }).Responses)
        {
            foreach (var policy in (page.Policies ?? []))
            {
                if (policy.PolicyName == policyName)
                {
                    try
                    {
                        await iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policy.Arn });
                    }
                    catch (AmazonServiceException exc)
                    {
                        if (exc.ErrorCode != "NoSuchEntity")
                        {
                            throw;
                        }
                    }

                    return;
                }
            }
        }
    }
}
