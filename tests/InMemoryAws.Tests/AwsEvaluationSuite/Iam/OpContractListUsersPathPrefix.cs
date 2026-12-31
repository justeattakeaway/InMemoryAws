// Translated from behavioral/iam/check_op_contract_list_users_path_prefix.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-listUsers-path-prefix</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractListUsersPathPrefix
{
    private const string Check = "op-contract-listUsers-path-prefix";

    /// <summary>
    /// PathPrefix filtering returns exactly the user we created under our unique path; a bogus pagination
    /// Marker is rejected by the service.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-listUsers-path-prefix")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var suffix = FidelityContext.UniqueName("sim2real-batch09-usr");
        var path = $"/{suffix}/";
        var userName = $"{suffix}-user";
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Path = path, Tags = [new Tag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        var resp = await iam.ListUsersAsync(new ListUsersRequest { PathPrefix = path });
        var users = (resp.Users ?? []);
        Ensure(users.Count == 1, $"expected exactly 1 user under {path}, got {Py.Repr(users)}");
        Ensure(users[0].UserName == userName, "users[0]['UserName'] == user_name");
        Ensure(users[0].Path == path, "users[0]['Path'] == path");

        // Error boundary: a Marker IAM never issued is a service-side rejection, not something
        // botocore's client-side model validation can catch (unlike a MaxItems range violation).
        try
        {
            await iam.ListUsersAsync(new ListUsersRequest { Marker = "not-a-real-continuation-token" });
            throw Fail("expected a service-side error for a bogus pagination Marker");
        }
        catch (AmazonServiceException exc)
        {
            var code = exc.ErrorCode;
            Ensure(code == "ValidationError", $"unexpected error code {code}: {exc.Message}");
            var message = exc.Message;
            Ensure(message == "Invalid Marker.", $"expected message 'Invalid Marker.', got {Py.Repr(message)}");
        }
    }
}
