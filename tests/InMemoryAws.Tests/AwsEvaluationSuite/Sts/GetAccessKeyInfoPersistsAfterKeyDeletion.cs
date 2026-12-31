// Translated from behavioral/sts/check_get_access_key_info_persists_after_key_deletion.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-access-key-info-persists-after-key-deletion</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetAccessKeyInfoPersistsAfterKeyDeletion
{
    /// <summary>
    /// GetAccessKeyInfo is a stateless prefix-decode, not a live lookup: it still resolves the account
    /// after the key is deleted.
    /// </summary>
    [Test]
    [DisplayName("sts.get-access-key-info-persists-after-key-deletion")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var sts = ctx.Sts;

        async Task<string> AccountId()
        {
            return (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        }

        List<IamTag> TagsKv()
        {
            return [new IamTag { Key = "sim2real:managed", Value = "true" }, new IamTag { Key = "sim2real:prefix", Value = "sim2real-behav" }];
        }

        AmazonIdentityManagementServiceClient iam = default!;
        async Task<(string, string, Dictionary<string, string>)> CreateUser()
        {
            var userName = FidelityContext.UniqueName("sim2real-behav-sts-user-");
            await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = TagsKv() });

            async Task DropUser()
            {
                try
                {
                    foreach (var k in ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = userName })).AccessKeyMetadata ?? []))
                    {
                        try
                        {
                            await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = k.AccessKeyId });
                        }
                        catch (AmazonServiceException exc)
                        {
                            if (exc.ErrorCode != "NoSuchEntity")
                            {
                                throw;
                            }
                        }
                    }
                }
                catch (AmazonServiceException exc)
                {
                    if (exc.ErrorCode != "NoSuchEntity")
                    {
                        throw;
                    }
                }

                try
                {
                    await iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName });
                }
                catch (AmazonServiceException exc)
                {
                    if (exc.ErrorCode != "NoSuchEntity")
                    {
                        throw;
                    }
                }
            }

            ctx.OnCleanup(DropUser);
            var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
            var creds = new Dictionary<string, string> { ["AccessKeyId"] = key.AccessKeyId, ["SecretAccessKey"] = key.SecretAccessKey };
            var userArn = (await iam.GetUserAsync(new GetUserRequest { UserName = userName })).User.Arn;
            return (userName, userArn, creds);
        }

        iam = ctx.Iam;

        var account = await AccountId();
        var (userName, userArn, userCreds) = await CreateUser();
        var accessKeyId = userCreds["AccessKeyId"];

        await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = accessKeyId });

        var remaining = ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = userName })).AccessKeyMetadata ?? []).Select(k => k.AccessKeyId).ToList();
        Ensure(!remaining.Contains(accessKeyId), Py.Repr((accessKeyId, remaining)));

        var resp = await sts.GetAccessKeyInfoAsync(new GetAccessKeyInfoRequest { AccessKeyId = accessKeyId });
        Ensure(resp.Account == account, Py.Repr(resp));
    }
}
