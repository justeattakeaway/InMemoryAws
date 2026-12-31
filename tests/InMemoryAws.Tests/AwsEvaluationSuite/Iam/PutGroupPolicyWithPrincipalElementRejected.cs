// Translated from behavioral/iam/check_put_group_policy_with_principal_element_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.put-group-policy-with-principal-element-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutGroupPolicyWithPrincipalElementRejected
{
    /// <summary>
    /// A group inline policy is identity-based, so PutGroupPolicy refuses a statement carrying a Principal
    /// with MalformedPolicyDocument and stores nothing; the same statement without it is kept. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_policies_elements_principal.html
    /// </summary>
    [Test]
    [DisplayName("iam.put-group-policy-with-principal-element-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var group = FidelityContext.UniqueName("sim2real-gpp-");
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = group });
        ctx.OnCleanup(Teardown(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = group }), "NoSuchEntity"));

        var kept = "without-principal";
        await iam.PutGroupPolicyAsync(new PutGroupPolicyRequest
        {
            GroupName = group,
            PolicyName = kept,
            PolicyDocument = Dumps(Statement()),
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteGroupPolicyAsync(new DeleteGroupPolicyRequest { GroupName = group, PolicyName = kept }),
            "NoSuchEntity"));
        JsonNode? control = Document((await WaitVisible(iam, group, kept, Math.Min(60.0, ctx.TimeLeftSeconds / 2)))!.PolicyDocument);
        Ensure(Py.Equal(control, Statement()), $"the control policy read back as {Py.Repr(control)}");

        var refused = "with-principal";
        var withPrincipal = Statement(principal: new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteGroupPolicyAsync(new DeleteGroupPolicyRequest { GroupName = group, PolicyName = refused }),
            "NoSuchEntity"));
        var got = await Refusal(() => iam.PutGroupPolicyAsync(new PutGroupPolicyRequest
        {
            GroupName = group,
            PolicyName = refused,
            PolicyDocument = Dumps(withPrincipal),
        }));
        var want = ("MalformedPolicyDocument", "Policy document should not specify a principal.");
        Ensure(got == want, $"PutGroupPolicy with a Principal answered {Py.Repr(got)}, expected {Py.Repr(want)}");

        // The control is already visible, so a stored refused policy would show; read three times
        // to catch one that surfaces late.
        var wantMissing = ("NoSuchEntity", $"The group policy with name {refused} cannot be found.");

        foreach (var _ in Enumerable.Range(0, 3))
        {
            var missing = await Refusal(() => iam.GetGroupPolicyAsync(new GetGroupPolicyRequest { GroupName = group, PolicyName = refused }));
            Ensure(
                missing == wantMissing,
                $"the refused policy was read back: GetGroupPolicy answered {Py.Repr(missing)}, expected {Py.Repr(wantMissing)}");
            var names = await PolicyNames(iam, group);
            Ensure(names.SequenceEqual([kept]), $"ListGroupPolicies returned {Py.Repr(names)}, expected only [{Py.Repr(kept)}]");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    private static JsonNode? Statement(JsonObject? principal = null)
    {
        var body = new JsonObject { ["Effect"] = "Allow", ["Action"] = "sns:ListTopics", ["Resource"] = "*" };
        if (principal is not null)
        {
            body["Principal"] = principal;
        }

        return new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray(body) };
    }

    /// <summary>
    /// `(code, message)` of the error `call` raises; a call that succeeds raises instead.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> call) =>
        IamFidelity.Error(call, answer => $"the call was expected to be refused but returned {Py.Repr(answer)}");

    /// <summary>
    /// Every inline policy name ListGroupPolicies returns for `group`, across all pages.
    /// </summary>
    private static async Task<List<string>> PolicyNames(AmazonIdentityManagementServiceClient iam, string group)
    {
        var found = new List<string>();
        await foreach (var page in iam.Paginators.ListGroupPolicies(new ListGroupPoliciesRequest { GroupName = group }).Responses)
        {
            foreach (var n in (page.PolicyNames ?? []))
            {
                found.Add(n);
            }
        }

        return found;
    }

    /// <summary>
    /// Poll until GetGroupPolicy reads `name` and ListGroupPolicies lists it; return the read.
    /// </summary>
    private static async Task<GetGroupPolicyResponse?> WaitVisible(AmazonIdentityManagementServiceClient iam, string group, string name, double budgetS)
    {
        var deadline = FidelityTime.Monotonic() + budgetS;

        while (true)
        {
            GetGroupPolicyResponse? got = null;

            try
            {
                got = await iam.GetGroupPolicyAsync(new GetGroupPolicyRequest { GroupName = group, PolicyName = name });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }

            var names = await PolicyNames(iam, group);

            if (got is not null && names.Contains(name))
            {
                return got;
            }

            if (FidelityTime.Monotonic() > deadline)
            {
                throw Fail(
                    $"after {budgetS:F0}s the stored policy is still not readable and listed: GetGroupPolicy found={Py.Repr(got is not null)}, ListGroupPolicies returned {Py.Repr(names)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
