// Translated from behavioral/iam/check_op_contract_get_account_authorization_details.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-getAccountAuthorizationDetails</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractGetAccountAuthorizationDetails
{
    private const string Check = "op-contract-getAccountAuthorizationDetails";

    /// <summary>
    /// GetAccountAuthorizationDetails lists a real user with its inline policy document exactly as
    /// submitted and its attached managed policy, and MaxItems=1 bounds each page to at most one user.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-getAccountAuthorizationDetails")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-behav-gaad-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new Tag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        var inlinePolicyName = "sim2real-inline";
        JsonNode? inlineDoc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListAllMyBuckets", ["Resource"] = "*" }),
        };
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = userName,
            PolicyName = inlinePolicyName,
            PolicyDocument = Dumps(inlineDoc),
        });
        ctx.OnCleanup(() => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = userName, PolicyName = inlinePolicyName }));

        var managedPolicyArn = "arn:aws:iam::aws:policy/ReadOnlyAccess";
        await iam.AttachUserPolicyAsync(new AttachUserPolicyRequest { UserName = userName, PolicyArn = managedPolicyArn });
        ctx.OnCleanup(() => iam.DetachUserPolicyAsync(new DetachUserPolicyRequest { UserName = userName, PolicyArn = managedPolicyArn }));

        UserDetail? found = null;
        string? marker = null;

        while (found is null)
        {
            var kwargs = new GetAccountAuthorizationDetailsRequest { Filter = ["User"], MaxItems = 1 };

            if (!string.IsNullOrEmpty(marker))
            {
                kwargs.Marker = marker;
            }

            var page = await iam.GetAccountAuthorizationDetailsAsync(kwargs);
            Ensure(
                (page.UserDetailList ?? []).Count <= 1,
                $"MaxItems=1 must bound the page server-side, got {(page.UserDetailList ?? []).Count} users");
            found = ((page.UserDetailList ?? []).Where(u => u.UserName == userName)).FirstOrDefault();

            if (page.IsTruncated != true || found is not null)
            {
                break;
            }

            marker = page.Marker;
        }

        Ensure(found is not null, $"user {Py.Repr(userName)} missing from GetAccountAuthorizationDetails");
        var inlinePolicies = (found?.UserPolicyList ?? []).ToDictionary(p => p.PolicyName, p => Document(p.PolicyDocument));
        Ensure(
            inlinePolicies.ContainsKey(inlinePolicyName),
            $"inline policy missing: {Py.Repr(inlinePolicies.Keys.Order(StringComparer.Ordinal).ToList())}");
        JsonNode? gotDoc = inlinePolicies[inlinePolicyName];
        Ensure(Py.Equal(gotDoc, inlineDoc), $"inline policy document mismatch: {Py.Str(gotDoc)} != {Py.Str(inlineDoc)}");
        var attachedArns = (found?.AttachedManagedPolicies ?? []).Select(p => p.PolicyArn).ToHashSet();
        Ensure(attachedArns.Contains(managedPolicyArn), $"attached policy missing: {Py.Repr(attachedArns)}");
    }
}
