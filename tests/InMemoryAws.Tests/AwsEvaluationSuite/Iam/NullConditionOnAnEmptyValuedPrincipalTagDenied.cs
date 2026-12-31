// Translated from behavioral/iam/check_null_condition_on_an_empty_valued_principal_tag_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.null-condition-on-an-empty-valued-principal-tag-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class NullConditionOnAnEmptyValuedPrincipalTagDenied
{
    private const string Check = "null-condition-on-an-empty-valued-principal-tag-denied";

    // Codes a fresh access key or a just-changed tag answers with until IAM authorization sees it.
    private static readonly (string, string) NotYet = ("AccessDenied", "InvalidClientTokenId");
    private static readonly Regex Details = new Regex(@"\. Go to (\S+#/authorization-details/)(\S+) for complete details", RegexOptions.CultureInvariant);
    private static readonly Regex Link = new Regex(@"https://(?:[a-z0-9-]+\.)*console\.aws\.amazon\.com/iam/home(?:\?region=[a-z0-9-]+)?#/authorization-details/", RegexOptions.CultureInvariant);
    private static readonly Regex AuthzId = new Regex(@"[A-Za-z0-9]{8,}", RegexOptions.CultureInvariant);

    /// <summary>
    /// A principal tag whose value is the empty string is present: a Null-true condition on its key denies
    /// the call while StringEquals "" allows another; with the tag removed both outcomes flip. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_policies_elements_condition_operators.html
    /// Reference: https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_iam-quotas.html
    /// </summary>
    [Test]
    [DisplayName("iam.null-condition-on-an-empty-valued-principal-tag-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var stem = FidelityContext.UniqueName("sim2real-behav-emptytag-");
        var user = $"{stem}-caller";
        var role = $"{stem}-subject";

        var made = await iam.CreateUserAsync(new CreateUserRequest
        {
            UserName = user,
            Tags = [new Tag { Key = "unit", Value = "" }, new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }), "NoSuchEntity"));
        var userArn = made.User.Arn;
        Ensure(
            Py.FullMatch($@"arn:aws[\w-]*:iam::{ctx.Account}:user/{Regex.Escape(user)}", userArn).Success,
            $"CreateUser returned an ARN of unexpected form: {Py.Repr(userArn)}");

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
        var madeRole = await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new Tag { Key = "probe", Value = stem }, new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity"));
        var roleArn = madeRole.Role.Arn;

        JsonNode? policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject
                {
                    ["Sid"] = "EqualsEmpty",
                    ["Effect"] = "Allow",
                    ["Action"] = "iam:ListRoleTags",
                    ["Resource"] = roleArn,
                    ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["aws:PrincipalTag/unit"] = "" } },
                },
                new JsonObject
                {
                    ["Sid"] = "OnlyWithoutTheKey",
                    ["Effect"] = "Allow",
                    ["Action"] = "iam:GetRole",
                    ["Resource"] = roleArn,
                    ["Condition"] = new JsonObject { ["Null"] = new JsonObject { ["aws:PrincipalTag/unit"] = "true" } },
                }),
        };
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = user, PolicyName = "unit-conditions", PolicyDocument = Dumps(policy) });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = user, PolicyName = "unit-conditions" }),
            "NoSuchEntity"));

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = user })).AccessKey;
        var keyId = key.AccessKeyId;
        ctx.OnCleanup(Teardown(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = user, AccessKeyId = keyId }), "NoSuchEntity"));
        var caller = ctx.IamClient(credentials: new BasicAWSCredentials(keyId, key.SecretAccessKey));

        var held = await UserTagsOnce(iam, user, t => t.ContainsKey("unit"), "after CreateUser");
        Ensure(held["unit"] == "", $"ListUserTags returned {Py.Repr(held["unit"])} under 'unit'; expected the empty value it was given");

        var seen = await UntilAllowed(
            () => caller.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = role }),
            "ListRoleTags under StringEquals \"\"");
        string? probe = ((seen.Tags ?? []).ToDictionary(t => t.Key, t => t.Value)).GetValueOrDefault("probe");
        Ensure(probe == stem, $"ListRoleTags as the caller read probe={Py.Repr(probe)}, expected {Py.Repr(stem)}");

        AmazonServiceException error = default!;
        GetRoleResponse gotRole = default!;
        var succeeded1 = false;
        try
        {
            gotRole = await caller.GetRoleAsync(new GetRoleRequest { RoleName = role });
            succeeded1 = true;
        }
        catch (AmazonServiceException exc)
        {
            error = exc;
        }

        if (succeeded1)
        {
            throw Fail($"GetRole under Null-true was allowed while the empty-valued tag is held: {Py.Repr(gotRole.Role.RoleName)}");
        }

        var got = (error.ErrorCode, error.Message);
        var want = ("AccessDenied", Denial(userArn, "iam:GetRole", role, error.Message));
        Ensure(got == want, $"GetRole with the empty-valued tag held gave {Py.Repr(got)}, expected {Py.Repr(want)}");

        await iam.UntagUserAsync(new UntagUserRequest { UserName = user, TagKeys = ["unit"] });
        var left = await UserTagsOnce(iam, user, t => !t.ContainsKey("unit"), "after UntagUser");
        Ensure(left.GetValueOrDefault("sim2real") == Check, $"UntagUser removed more than 'unit': {Py.Repr(left)}");

        var fetched = await UntilAllowed(
            () => caller.GetRoleAsync(new GetRoleRequest { RoleName = role }),
            "GetRole under Null-true once the key is gone");
        Ensure(fetched.Role.Arn == roleArn, $"GetRole as the caller returned {Py.Repr(fetched.Role.Arn)}, expected the role it names");

        error = await UntilRefused(
            () => caller.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = role }),
            "ListRoleTags under StringEquals \"\" once the key is gone");
        got = (error.ErrorCode, error.Message);
        want = ("AccessDenied", Denial(userArn, "iam:ListRoleTags", role, error.Message));
        Ensure(got == want, $"ListRoleTags without the tag gave {Py.Repr(got)}, expected {Py.Repr(want)}");
    }

    /// <summary>
    /// `call()`'s answer once authorization admits it; ten tries, backing off from 1 s.
    /// </summary>
    private static async Task<T> UntilAllowed<T>(Func<Task<T>> call, string label)
    {
        var wait = 1.0;
        AmazonServiceException? last = null;

        foreach (var _ in Enumerable.Range(0, 10))
        {
            try
            {
                return await call();
            }
            catch (AmazonServiceException exc)
            {
                last = exc;

                if (!new[] { NotYet.Item1, NotYet.Item2 }.Contains(last!.ErrorCode))
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(wait));
            wait = Math.Min(wait * 2, 16.0);
        }

        throw Fail($"{label} stayed refused after ten tries, last answer {Py.Repr(last)}");
    }

    /// <summary>
    /// The error `call()` raises once authorization refuses it; ten tries, backing off from 1 s. A success
    /// meanwhile means the earlier tag set is still in effect.
    /// </summary>
    private static async Task<AmazonServiceException> UntilRefused(Func<Task> call, string label)
    {
        var wait = 1.0;

        foreach (var _ in Enumerable.Range(0, 10))
        {
            try
            {
                await call();
            }
            catch (AmazonServiceException exc)
            {
                var error = exc;

                if (error.ErrorCode != "InvalidClientTokenId")
                {
                    return error;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(wait));
            wait = Math.Min(wait * 2, 16.0);
        }

        throw Fail($"{label} was still allowed after ten tries");
    }

    /// <summary>
    /// The user's tags once `settled(tags)` holds; ten reads, backing off from 1 s.
    /// </summary>
    private static async Task<Dictionary<string, string>> UserTagsOnce(AmazonIdentityManagementServiceClient iam, string user, Func<Dictionary<string, string>, bool> settled, string label)
    {
        var wait = 1.0;
        var held = new Dictionary<string, string>();

        foreach (var _ in Enumerable.Range(0, 10))
        {
            held = ((await iam.ListUserTagsAsync(new ListUserTagsRequest { UserName = user })).Tags ?? []).ToDictionary(t => t.Key, t => t.Value);

            if (settled(held))
            {
                return held;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(wait));
            wait = Math.Min(wait * 2, 8.0);
        }

        throw Fail($"{label}: ListUserTags still returned {Py.Repr(held)} after ten reads");
    }

    /// <summary>
    /// The exact AccessDenied text for `action` on `role`; the console link and the authorization id it
    /// carries differ per request, so both are read back from `message` and held to their form.
    /// </summary>
    private static string Denial(string userArn, string action, string role, string message)
    {
        var found = Py.Search(Details, message);
        var (link, authz) = found.Success ? (found.Groups[1].Value, found.Groups[2].Value) : ("<missing link>", "<missing id>");
        Ensure(Py.FullMatch(Link, link).Success, $"the denial's console link has an unexpected form: {Py.Repr(link)}");
        Ensure(Py.FullMatch(AuthzId, authz).Success, $"the denial's authorization id is not an alphanumeric token: {authz.Length} characters");
        return $"User: {userArn} is not authorized to perform: {action} on resource: role {role} because no identity-based policy allows the {action} action. Go to {link}{authz} for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: {authz}";
    }
}
