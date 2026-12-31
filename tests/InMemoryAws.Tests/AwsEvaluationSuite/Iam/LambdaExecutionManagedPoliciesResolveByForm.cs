// Translated from behavioral/iam/check_lambda_execution_managed_policies_resolve_by_form.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.lambda-execution-managed-policies-resolve-by-form</summary>
[Category("AwsEvaluationSuite")]
public sealed class LambdaExecutionManagedPoliciesResolveByForm
{
    // : Each policy -> its path in the AWS-owned namespace.
    private static readonly Dictionary<string, string> Policies = new Dictionary<string, string>
    {
        ["AWSLambdaBasicExecutionRole"] = "/service-role/",
        ["AWSLambdaVPCAccessExecutionRole"] = "/service-role/",
        ["AWSLambdaKinesisExecutionRole"] = "/service-role/",
        ["AWSLambdaSQSQueueExecutionRole"] = "/service-role/",
        ["AWSLambdaDynamoDBExecutionRole"] = "/service-role/",
    };

    /// <summary>
    /// GetPolicy on each AWS managed Lambda execution-role policy, by its ARN in the caller's partition,
    /// returns that ARN, its /service-role/ path, an ANPA id and a vN default version whose
    /// GetPolicyVersion document is a policy document; the content itself is not graded.
    /// </summary>
    [Test]
    [DisplayName("iam.lambda-execution-managed-policies-resolve-by-form")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var partition = await Partition(ctx);

        foreach (var (name, path) in (Policies.Select(x => (x.Key, x.Value))))
        {
            var arn = $"arn:{partition}:iam::aws:policy{path}{name}";
            var policy = (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = arn })).Policy;
            Ensure(policy.PolicyName == name, $"GetPolicy({Py.Repr(arn)}) PolicyName {Py.Repr(policy.PolicyName)}");
            Ensure(policy.Arn == arn, $"GetPolicy({Py.Repr(arn)}) answered for {Py.Repr(policy.Arn)}");
            Ensure(policy.Path == path, $"GetPolicy({Py.Repr(arn)}) Path {Py.Repr(policy.Path)}");
            Ensure(policy.IsAttachable!.Value == true, $"GetPolicy({Py.Repr(arn)}) IsAttachable {Py.Repr(policy.IsAttachable)}");
            Ensure(Py.FullMatch(@"ANPA[A-Z0-9]{17}", policy.PolicyId).Success, $"GetPolicy({Py.Repr(arn)}) PolicyId {Py.Repr(policy.PolicyId)}");
            var defaultVersion = policy.DefaultVersionId;
            Ensure(Py.FullMatch(@"v[1-9][0-9]*", defaultVersion).Success, $"GetPolicy({Py.Repr(arn)}) DefaultVersionId {Py.Repr(defaultVersion)}");

            var version = (await iam.GetPolicyVersionAsync(new GetPolicyVersionRequest { PolicyArn = arn, VersionId = defaultVersion })).PolicyVersion;
            Ensure(version.VersionId == defaultVersion, $"GetPolicyVersion({Py.Repr(arn)}) answered version {Py.Repr(version.VersionId)}");
            Ensure(version.IsDefaultVersion!.Value == true, $"GetPolicyVersion({Py.Repr(arn)}) IsDefaultVersion {Py.Repr(version.IsDefaultVersion)}");
            JsonNode? document = Document(version.Document);
            Ensure(
                document is JsonObject && Py.Equal(document?["Version"], "2012-10-17"),
                $"default version of {Py.Repr(arn)} is not a 2012-10-17 policy document: {Py.Repr(document)}");
            var statements = document?["Statement"];

            if (statements is JsonObject)
            {
                statements = new JsonArray((JsonNode?)statements?.DeepClone());
            }

            Ensure(statements is JsonArray && Truthy(statements), $"default version of {Py.Repr(arn)} has no statement: {Py.Repr(document)}");
            var shapes = statements!.AsArray().Select(s => (new object?[]
            {
                "Allow",
                "Deny",
            }.Any(x => Py.Equal(x, s?["Effect"])), JsonHas(s, "Action") || JsonHas(s, "NotAction"))).ToList();
            Ensure(
                shapes.SequenceEqual(Enumerable.Repeat((true, true), statements!.AsArray().Count).ToList()),
                $"default version of {Py.Repr(arn)}: every statement needs an Allow/Deny Effect and an Action, got {Py.Repr(statements)}");
        }
    }

    /// <summary>
    /// The caller's partition, taken from its own ARN.
    /// </summary>
    private static async Task<string> Partition(FidelityContext ctx)
    {
        var arn = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        var parts = arn.Split(":").ToList();
        Ensure(
            parts.Count > 2 && parts[0] == "arn" && !string.IsNullOrEmpty(parts[1]),
            $"GetCallerIdentity returned Arn {Py.Repr(arn)}, from which no partition can be read");
        return parts[1];
    }
}
