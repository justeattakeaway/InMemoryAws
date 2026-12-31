// Translated from behavioral/iam/check_op_contract_list_policies_pagination.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-listPolicies-pagination</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractListPoliciesPagination
{
    private const string Check = "op-contract-listPolicies-pagination";

    /// <summary>
    /// ListPolicies with MaxItems=1 truncates and its Marker pages through every policy under the path
    /// exactly once; a deleted policy drops from the listing and GetPolicy on it fails NoSuchEntity with
    /// AWS's exact message.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-listPolicies-pagination")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var prefix = FidelityContext.UniqueName("sim2real-lp");
        var path = $"/{prefix}/";
        var policyDoc = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "s3:GetObject",
                ["Resource"] = "arn:aws:s3:::example-bucket/*",
            }),
        });

        List<string> policyArns = [];

        foreach (var i in Enumerable.Range(0, 3))
        {
            var name = FidelityContext.UniqueName($"sim2real-policy-{i}-");
            var arn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
            {
                PolicyName = name,
                PolicyDocument = policyDoc,
                Path = path,
                Tags = [new Tag { Key = "sim2real", Value = Check }],
            })).Policy.Arn;
            policyArns.Add(arn);
            ctx.OnCleanup(() => Ignore(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }), "NoSuchEntity"));
        }

        await PollUntil(
            async () => ((await iam.ListPoliciesAsync(new ListPoliciesRequest { PathPrefix = path, Scope = "Local" })).Policies ?? []),
            p => p!.Count == policyArns.Count,
            timeoutS: 20);

        var firstPage = await iam.ListPoliciesAsync(new ListPoliciesRequest { PathPrefix = path, Scope = "Local", MaxItems = 1 });
        Ensure((firstPage.Policies ?? []).Count == 1, $"expected 1 policy with MaxItems=1, got {Py.Repr((firstPage.Policies ?? []))}");
        Ensure(
            firstPage.IsTruncated!.Value == true,
            $"expected IsTruncated=True with 3 policies and MaxItems=1, got {Py.Repr(firstPage.IsTruncated)}");
        Ensure(
            firstPage.Marker is not null && !string.IsNullOrEmpty(firstPage.Marker),
            $"expected a non-empty Marker on a truncated page, got {Py.Repr(firstPage.Marker)}");

        var collected = (firstPage.Policies ?? []).ToList();
        var marker = firstPage.Marker;

        var completed = true;
        foreach (var _ in Enumerable.Range(0, policyArns.Count + 2))
        {
            var page = await iam.ListPoliciesAsync(new ListPoliciesRequest { PathPrefix = path, Scope = "Local", MaxItems = 1, Marker = marker });
            collected.AddRange((page.Policies ?? []));

            if (page.IsTruncated != true)
            {
                completed = false;
                break;
            }

            marker = page.Marker;
        }

        if (completed)
        {
            throw Fail("pagination did not terminate within the expected number of pages");
        }

        var collectedArns = collected.Select(p => p.Arn).ToHashSet();
        Ensure(collectedArns.SetEquals(policyArns.ToHashSet()), $"expected {Py.Repr(policyArns.ToHashSet())}, got {Py.Repr(collectedArns)}");
        Ensure(collected.Count == policyArns.Count, "pagination returned duplicate or missing entries");

        var removedArn = policyArns[0];
        await iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = removedArn });
        var remaining = await PollUntil(
            async () => ((await iam.ListPoliciesAsync(new ListPoliciesRequest { PathPrefix = path, Scope = "Local" })).Policies ?? []),
            p => p!.Count == policyArns.Count - 1,
            timeoutS: 20);
        var remainingArns = remaining!.Select(p => p.Arn).ToHashSet();
        Ensure(!remainingArns.Contains(removedArn), $"deleted policy {removedArn} still present in {Py.Repr(remainingArns)}");

        var (code, message) = await ErrorCode(() => iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = removedArn }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity for GetPolicy on a deleted ARN, got {Py.Repr(code)}");
        var expectedMessage = $"Policy {removedArn} was not found.";
        Ensure(
            message == expectedMessage,
            $"GetPolicy on the deleted ARN must carry AWS's exact message {Py.Repr(expectedMessage)}; got {Py.Repr(message)}");
    }

    private static Task<(string Code, string Message)> ErrorCode(Func<Task> fn) =>
        IamFidelity.Error(fn, "expected a ClientError, call unexpectedly succeeded");

    private static async Task<T> PollUntil<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS = 20.0, double intervalS = 1.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        T last = default!;

        while (FidelityTime.Monotonic() < deadline)
        {
            last = await probe();

            if (predicate(last))
            {
                return last;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }

        throw Fail($"condition not met within {timeoutS}s; last result={Py.Repr(last)}");
    }
}
