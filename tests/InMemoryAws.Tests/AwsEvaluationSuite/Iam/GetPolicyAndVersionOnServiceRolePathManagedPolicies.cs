// Translated from behavioral/iam/check_get_policy_and_version_on_service_role_path_managed_policies.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.get-policy-and-version-on-service-role-path-managed-policies</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetPolicyAndVersionOnServiceRolePathManagedPolicies
{
    private static readonly (string, string) PolicyNames = ("AmazonAppStreamServiceAccess", "AWSLambdaBasicExecutionRole");

    /// <summary>
    /// GetPolicy on an AWS managed policy under the /service-role/ path returns its fixed ARN, that path
    /// and an attachable policy; GetPolicyVersion on its default version returns a document whose every
    /// statement has an Allow or Deny effect and an action.
    /// </summary>
    [Test]
    [DisplayName("iam.get-policy-and-version-on-service-role-path-managed-policies")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var byName = new Dictionary<string, string>();

        await foreach (var page in iam.Paginators.ListPolicies(new ListPoliciesRequest { Scope = "AWS", PathPrefix = "/service-role/" }).Responses)
        {
            foreach (var p in (page.Policies ?? []))
            {
                byName[p.PolicyName] = p.Arn;
            }
        }

        var missing = (new[] { PolicyNames.Item1, PolicyNames.Item2 }.ToHashSet()).Except(byName.Keys.ToHashSet()).ToHashSet();
        Ensure(missing.Count == 0, $"ListPolicies(Scope=AWS, PathPrefix=/service-role/) is missing {Py.Repr(missing)}");

        foreach (var name in new[] { PolicyNames.Item1, PolicyNames.Item2 })
        {
            var arn = byName[name];
            var partition = arn.Split(":").ToList()[1];
            Ensure(arn == $"arn:{partition}:iam::aws:policy/service-role/{name}", $"ListPolicies Arn for {Py.Repr(name)}: {Py.Repr(arn)}");
            var policy = (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = arn })).Policy;
            Ensure(policy.PolicyName == name, $"GetPolicy({Py.Repr(arn)}) PolicyName {Py.Repr(policy.PolicyName)}");
            Ensure(policy.Arn == arn, $"GetPolicy({Py.Repr(arn)}) answered for {Py.Repr(policy.Arn)}");
            Ensure(policy.Path == "/service-role/", $"GetPolicy({Py.Repr(arn)}) Path {Py.Repr(policy.Path)}");
            Ensure(policy.IsAttachable!.Value == true, $"GetPolicy({Py.Repr(arn)}) IsAttachable {Py.Repr(policy.IsAttachable)}");
            Ensure(Py.FullMatch(@"ANPA[A-Z0-9]{17}", policy.PolicyId).Success, $"GetPolicy({Py.Repr(arn)}) PolicyId {Py.Repr(policy.PolicyId)}");
            var defaultVersion = policy.DefaultVersionId;
            Ensure(Py.FullMatch(@"v[1-9][0-9]*", defaultVersion).Success, $"GetPolicy({Py.Repr(arn)}) DefaultVersionId {Py.Repr(defaultVersion)}");

            var version = (await iam.GetPolicyVersionAsync(new GetPolicyVersionRequest { PolicyArn = arn, VersionId = defaultVersion })).PolicyVersion;
            Ensure(version.VersionId == defaultVersion, $"GetPolicyVersion({Py.Repr(arn)}) answered version {Py.Repr(version.VersionId)}");
            Ensure(version.IsDefaultVersion!.Value == true, $"GetPolicyVersion({Py.Repr(arn)}) IsDefaultVersion {Py.Repr(version.IsDefaultVersion)}");
            JsonNode? document = Document(version.Document);
            Ensure(
                Py.Equal(document!["Version"], "2012-10-17"),
                $"default version of {Py.Repr(arn)} has policy language version {Py.Repr(document!["Version"])}");
            JsonNode? statements = document!["Statement"];
            Ensure(
                statements is JsonArray && statements!.AsArray().Count >= 1,
                $"default version of {Py.Repr(arn)} has no statement list: {Py.Repr(statements)}");
            var shapes = statements!.AsArray().Select(s => (new object?[]
            {
                "Allow",
                "Deny",
            }.Any(x => Py.Equal(x, s?["Effect"])), JsonHas(s, "Action"))).ToList();
            Ensure(
                shapes.SequenceEqual(Enumerable.Repeat((true, true), statements!.AsArray().Count).ToList()),
                $"default version of {Py.Repr(arn)}: every statement needs an Allow/Deny Effect and an Action, got {Py.Repr(statements)}");
        }
    }
}
