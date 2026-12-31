// Translated from behavioral/iam/check_put_group_policy_members_read_back_as_given_with_punctuated_name_and_latin1_text.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.put-group-policy-members-read-back-as-given-with-punctuated-name-and-latin1-text</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutGroupPolicyMembersReadBackAsGivenWithPunctuatedNameAndLatin1Text
{
    // Every punctuation character the policy-name pattern admits: _ + = , . @ -
    private const string PolicyName = "team_a+b=c,d.e@f-g";

    // A Condition value outside ASCII but inside Latin-1, which the document pattern admits.
    private static readonly JsonNode? Document = new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Sid"] = "ReadQueuesForTheTeam",
            ["Effect"] = "Allow",
            ["Action"] = new JsonArray("sqs:ListQueues", "sqs:GetQueueAttributes"),
            ["Resource"] = "*",
            ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["aws:PrincipalTag/team"] = "\u00e9quipe-f\u00fcr-a\u00f1o" } },
        }),
    };

    /// <summary>
    /// GetGroupPolicy returns GroupName, PolicyName and PolicyDocument exactly as PutGroupPolicy set them,
    /// for a name using every allowed punctuation mark and a document holding Latin-1 text. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/APIReference/API_PutGroupPolicy.html
    /// </summary>
    [Test]
    [DisplayName("iam.put-group-policy-members-read-back-as-given-with-punctuated-name-and-latin1-text")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var group = FidelityContext.UniqueName("sim2real-gp-");
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = group });
        ctx.OnCleanup(Teardown(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = group }), "NoSuchEntity"));

        await iam.PutGroupPolicyAsync(new PutGroupPolicyRequest
        {
            GroupName = group,
            PolicyName = PolicyName,
            PolicyDocument = Dumps(Document, ensureAscii: false),
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteGroupPolicyAsync(new DeleteGroupPolicyRequest { GroupName = group, PolicyName = PolicyName }),
            "NoSuchEntity"));

        var (got, names) = await Converged(iam, group, Math.Min(60.0, ctx.TimeLeftSeconds / 2));
        Ensure(got!.GroupName == group, $"GroupName read back as {Py.Repr(got!.GroupName)}, expected {Py.Repr(group)}");
        Ensure(got!.PolicyName == PolicyName, $"PolicyName read back as {Py.Repr(got!.PolicyName)}, expected {Py.Repr(PolicyName)}");
        Ensure(
            Py.Equal(Document(got!.PolicyDocument), Document),
            $"PolicyDocument read back as {Py.Repr(Document(got!.PolicyDocument))}, expected {Py.Repr(Document)}");
        Ensure(names.SequenceEqual([PolicyName]), $"ListGroupPolicies returned {Py.Repr(names)}, expected [{Py.Repr(PolicyName)}]");
    }

    /// <summary>
    /// Poll GetGroupPolicy and ListGroupPolicies until the policy is readable and listed.
    /// </summary>
    private static async Task<(GetGroupPolicyResponse?, List<string>)> Converged(AmazonIdentityManagementServiceClient iam, string group, double budgetS)
    {
        var deadline = FidelityTime.Monotonic() + budgetS;

        while (true)
        {
            GetGroupPolicyResponse? got = null;

            try
            {
                got = await iam.GetGroupPolicyAsync(new GetGroupPolicyRequest { GroupName = group, PolicyName = PolicyName });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }

            var names = new List<string>();
            await foreach (var page in iam.Paginators.ListGroupPolicies(new ListGroupPoliciesRequest { GroupName = group }).Responses)
            {
                foreach (var n in (page.PolicyNames ?? []))
                {
                    names.Add(n);
                }
            }

            if (got is not null && names.Contains(PolicyName))
            {
                return (got, names);
            }

            if (FidelityTime.Monotonic() > deadline)
            {
                throw Fail(
                    $"after {budgetS:F0}s the policy is still not readable and listed: GetGroupPolicy found={Py.Repr(got is not null)}, ListGroupPolicies returned {Py.Repr(names)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
