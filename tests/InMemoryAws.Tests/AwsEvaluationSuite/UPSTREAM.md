# Upstream checks

Every check in the tracked directories of AWS's [emulator evaluation suite](https://github.com/aws/aws-emulator-evaluation-suite),
and what became of it here. `tools/SyncEvaluationSuite` writes this file from upstream and the
ports' headers; see [README.md](README.md#keeping-up-with-upstream) for how to update the suite.

Pinned commit: [`8105249`](https://github.com/aws/aws-emulator-evaluation-suite/tree/8105249defdbe2bc58a38aabfe5ac240df3eb4e3) (`8105249defdbe2bc58a38aabfe5ac240df3eb4e3`)

Edit by hand only:

- **Reasons:** the last cell of a check that isn't ported. Write one into a `**new**` row to
  decide not to port it.
- **Reviews:** set a `**review**` row (a check that isn't ported changed upstream) back to
  `not ported` once its reason still holds.
- **Directories:** add a `## behavioral/<directory>` heading to start tracking one.

Statuses: `ported`, `known gap: <FidelityGap>` (ported, skipped until fixed), `not ported`,
and the ones to act on: `**new**` (port it or give a reason), `**stale**` (upstream changed the
check since the commit in its port's header), `**review**` and `**removed upstream**` (delete
the port). The *Last changed* column is the last upstream commit to change the check.

## Summary

| Directory | Checks | Ported | Known gaps | Not ported | To do |
|---|---:|---:|---:|---:|---:|
| [`dynamodb`](#behavioraldynamodb) | 1928 | 1818 | 43 | 110 | 0 |
| [`dynamodbstreams`](#behavioraldynamodbstreams) | 27 | 27 | 0 | 0 | 0 |
| [`dynamodb__dynamodbstreams`](#behavioraldynamodb__dynamodbstreams) | 3 | 1 | 0 | 2 | 0 |
| [`eventbridgev2`](#behavioraleventbridgev2) | 21 | 0 | 0 | 21 | 0 |
| [`eventbridgev2__iam__sns__sqs`](#behavioraleventbridgev2__iam__sns__sqs) | 2 | 0 | 0 | 2 | 0 |
| [`eventbridgev2__iam__sqs`](#behavioraleventbridgev2__iam__sqs) | 23 | 0 | 0 | 23 | 0 |
| [`events`](#behavioralevents) | 331 | 315 | 9 | 16 | 0 |
| [`events__iam__lambda__sqs`](#behavioralevents__iam__lambda__sqs) | 1 | 0 | 0 | 1 | 0 |
| [`events__iam__sns__sqs__sts`](#behavioralevents__iam__sns__sqs__sts) | 1 | 1 | 0 | 0 | 0 |
| [`events__iam__sqs__stepfunctions`](#behavioralevents__iam__sqs__stepfunctions) | 3 | 0 | 0 | 3 | 0 |
| [`events__iam__sts`](#behavioralevents__iam__sts) | 3 | 3 | 0 | 0 | 0 |
| [`events__sqs`](#behavioralevents__sqs) | 124 | 123 | 2 | 1 | 0 |
| [`sns`](#behavioralsns) | 346 | 315 | 1 | 31 | 0 |
| [`sns__sqs`](#behavioralsns__sqs) | 123 | 121 | 4 | 2 | 0 |
| [`sqs`](#behavioralsqs) | 527 | 504 | 10 | 23 | 0 |
| [`s3`](#behaviorals3) | 1747 | 1665 | 13 | 82 | 0 |
| [`s3__sqs`](#behaviorals3__sqs) | 29 | 26 | 0 | 3 | 0 |
| [`s3__sns__sqs`](#behaviorals3__sns__sqs) | 6 | 6 | 0 | 0 | 0 |
| [`events__s3__sqs`](#behavioralevents__s3__sqs) | 43 | 42 | 2 | 1 | 0 |
| [`events__s3`](#behavioralevents__s3) | 1 | 1 | 0 | 0 | 0 |
| [`events__sns__sqs`](#behavioralevents__sns__sqs) | 2 | 2 | 0 | 0 | 0 |
| [`iam`](#behavioraliam) | 604 | 306 | 1 | 298 | 0 |
| [`sts`](#behavioralsts) | 232 | 161 | 4 | 71 | 0 |
| [`iam__sts`](#behavioraliam__sts) | 9 | 7 | 0 | 2 | 0 |
| [`iam__s3`](#behavioraliam__s3) | 21 | 17 | 0 | 4 | 0 |
| [`iam__s3__sts`](#behavioraliam__s3__sts) | 8 | 7 | 0 | 1 | 0 |
| [`iam__sqs__sts`](#behavioraliam__sqs__sts) | 8 | 8 | 0 | 0 | 0 |
| [`iam__sns`](#behavioraliam__sns) | 4 | 4 | 0 | 0 | 0 |
| [`iam__sqs`](#behavioraliam__sqs) | 1 | 0 | 0 | 1 | 0 |
| [`dynamodb__iam__sts`](#behavioraldynamodb__iam__sts) | 22 | 21 | 0 | 1 | 0 |
| [`dynamodb__dynamodbstreams__iam__sts`](#behavioraldynamodb__dynamodbstreams__iam__sts) | 2 | 2 | 0 | 0 | 0 |
| [`events__iam__sqs__sts`](#behavioralevents__iam__sqs__sts) | 1 | 1 | 0 | 0 | 0 |
| [`events__sts`](#behavioralevents__sts) | 1 | 1 | 0 | 0 | 0 |
| **Total** | **6204** | **5505** | **89** | **699** | **0** |

### Not ported, by reason

| Reason | Checks |
|---|---:|
| CloudFormation stacks | 75 |
| S3 (exports and imports) | 75 |
| KMS keys | 67 |
| IAM policy simulator (not implemented yet) | 48 |
| EventBridge v2 | 46 |
| IAM MFA devices (not implemented yet) | 46 |
| IAM SSH keys, certificates and service-specific credentials (not implemented yet) | 45 |
| IAM last-accessed, credential and account reports (not implemented yet) | 42 |
| IAM SAML providers and AssumeRoleWithSAML (not implemented yet) | 33 |
| IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) | 31 |
| Cognito user or identity pools | 20 |
| IAM login profiles and the password policy (not implemented yet) | 20 |
| IAM service-linked roles (not implemented yet) | 17 |
| IAM outbound web identity federation (not implemented yet) | 15 |
| IAM workload identity (not implemented yet) | 14 |
| HTTP/S or Lambda endpoints, which these checks build from Lambda functions and IAM roles | 13 |
| IAM delegation requests (not implemented yet) | 10 |
| Kinesis streaming destinations | 10 |
| IAM account aliases and settings (not implemented yet) | 9 |
| S3 Control access points | 7 |
| S3 Tables | 7 |
| AWS Organizations features and AssumeRoot (not implemented yet) | 6 |
| Application Auto Scaling | 6 |
| EC2 and Systems Manager | 6 |
| Lambda functions, with IAM roles | 5 |
| CloudWatch Logs delivery-status logging (IAM, Logs) | 4 |
| Firehose subscriptions (Firehose, S3, IAM) | 4 |
| Lambda targets | 4 |
| Step Functions targets | 4 |
| CloudWatch metrics | 2 |
| IAM roles, role assumption and Lambda | 2 |
| AWS CLI, which this check runs as a process | 1 |
| CloudTrail | 1 |
| CloudWatch Logs targets | 1 |
| CloudWatch alarms | 1 |
| Kinesis targets | 1 |
| Secrets Manager | 1 |

### Known gaps, by root cause

| `FidelityGap` | Checks |
|---|---:|
| `EmulatorBudget` | 27 |
| `DynamoDbThroughput` | 20 |
| `Other` | 10 |
| `Validation` | 7 |
| `EventBridgeUngrantedTargets` | 6 |
| `DynamoDbAuthentication` | 5 |
| `DynamoDbTransactionConflicts` | 5 |
| `SecureTransport` | 3 |
| `S3ObjectSize` | 2 |
| `SnsUngrantedQueues` | 2 |
| `DynamoDbDetail` | 1 |
| `SourceVpce` | 1 |

## behavioral/dynamodb

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `dynamodb.32-way-conditional-counter-no-lost-update-with-audit-trail` | `4df2823` | ported | `DynamoDb/Check32WayConditionalCounterNoLostUpdateWithAuditTrail.cs` |
| `dynamodb.50-table-fanout-item-isolation-and-scan-exactness` | `4df2823` | ported | `DynamoDb/Check50TableFanoutItemIsolationAndScanExactness.cs` |
| `dynamodb.absence-condition-holds-with-no-previous-item` | `4df2823` | ported | `DynamoDb/AbsenceConditionHoldsWithNoPreviousItem.cs` |
| `dynamodb.all-projected-attributes-select-serves-include-index-projection` | `4df2823` | ported | `DynamoDb/AllProjectedAttributesSelectServesIncludeIndexProjection.cs` |
| `dynamodb.atomic-counter-and-set-add-survive-concurrent-updates` | `4df2823` | ported | `DynamoDb/AtomicCounterAndSetAddSurviveConcurrentUpdates.cs` |
| `dynamodb.atomic-counter-on-missing-attribute` | `4df2823` | ported | `DynamoDb/AtomicCounterOnMissingAttribute.cs` |
| `dynamodb.atomic-decrement` | `4df2823` | ported | `DynamoDb/AtomicDecrement.cs` |
| `dynamodb.atomic-increment` | `4df2823` | ported | `DynamoDb/AtomicIncrement.cs` |
| `dynamodb.attribute-name-length-limit` | `4df2823` | ported | `DynamoDb/AttributeNameLengthLimit.cs` |
| `dynamodb.attribute-names-are-case-sensitive` | `4df2823` | ported | `DynamoDb/AttributeNamesAreCaseSensitive.cs` |
| `dynamodb.attribute-updates-add-delete-on-absent-item` | `4df2823` | ported | `DynamoDb/AttributeUpdatesAddDeleteOnAbsentItem.cs` |
| `dynamodb.attribute-updates-add-delete-put-return-values-on-existing-item` | `4df2823` | ported | `DynamoDb/AttributeUpdatesAddDeletePutReturnValuesOnExistingItem.cs` |
| `dynamodb.attribute-updates-update-item-item-size-409600-byte-boundary` | `4df2823` | ported | `DynamoDb/AttributeUpdatesUpdateItemItemSize409600ByteBoundary.cs` |
| `dynamodb.attribute-value-union-requires-exactly-one-member` | `4df2823` | ported | `DynamoDb/AttributeValueUnionRequiresExactlyOneMember.cs` |
| `dynamodb.attribute-value-union-requires-exactly-one-member-rejected` | `4df2823` | ported | `DynamoDb/AttributeValueUnionRequiresExactlyOneMemberRejected.cs` |
| `dynamodb.autoscaling-and-kinesis-destination-defaults` | `4df2823` | ported | `DynamoDb/AutoscalingAndKinesisDestinationDefaults.cs` |
| `dynamodb.awsjson-epoch-timestamp-survives-two-deserializers` | `4df2823` | not ported | IAM roles, role assumption and Lambda |
| `dynamodb.awsjson-error-code-carrier-is-body-only-rejected` | `4df2823` | not ported | IAM roles, role assumption and Lambda |
| `dynamodb.backup-by-table-arn-describes-source-table` | `5861b92` | ported | `DynamoDb/BackupByTableArnDescribesSourceTable.cs` |
| `dynamodb.backup-create-describe-delete-lifecycle` | `4df2823` | ported | `DynamoDb/BackupCreateDescribeDeleteLifecycle.cs` |
| `dynamodb.backup-create-describe-list-delete-404` | `4df2823` | ported | `DynamoDb/BackupCreateDescribeListDelete404.cs` |
| `dynamodb.backup-lifecycle-create-describe-delete-404` | `4df2823` | ported | `DynamoDb/BackupLifecycleCreateDescribeDelete404.cs` |
| `dynamodb.backup-not-found` | `4df2823` | ported | `DynamoDb/BackupNotFound.cs` |
| `dynamodb.backup-outlives-its-deleted-table-and-restores-its-items-under-the-freed-name` | `8105249` | ported | `DynamoDb/BackupOutlivesItsDeletedTableAndRestoresItsItemsUnderTheFreedName.cs` |
| `dynamodb.batch-execute-statement-25-conditional-updates-answer-in-statement-order` | `763441b` | ported | `DynamoDb/BatchExecuteStatement25ConditionalUpdatesAnswerInStatementOrder.cs` |
| `dynamodb.batch-execute-statement-26-selects-rejected-25-answer-in-order` | `763441b` | ported | `DynamoDb/BatchExecuteStatement26SelectsRejected25AnswerInOrder.cs` |
| `dynamodb.batch-execute-statement-26-updates-rejected-and-none-applied` | `763441b` | ported | `DynamoDb/BatchExecuteStatement26UpdatesRejectedAndNoneApplied.cs` |
| `dynamodb.batch-execute-statement-absent-table-per-slot-resource-not-found` | `4df2823` | ported | `DynamoDb/BatchExecuteStatementAbsentTablePerSlotResourceNotFound.cs` |
| `dynamodb.batch-execute-statement-begins-with-binary-set-parameter-fails-only-its-statement` | `8105249` | ported | `DynamoDb/BatchExecuteStatementBeginsWithBinarySetParameterFailsOnlyItsStatement.cs` |
| `dynamodb.batch-execute-statement-condition-and-duplicate-failures-echo-table-name` | `4df2823` | ported | `DynamoDb/BatchExecuteStatementConditionAndDuplicateFailuresEchoTableName.cs` |
| `dynamodb.batch-execute-statement-condition-failure-returns-item-in-error` | `4df2823` | ported | `DynamoDb/BatchExecuteStatementConditionFailureReturnsItemInError.cs` |
| `dynamodb.batch-execute-statement-consistent-read-is-billed-per-member` | `4df2823` | ported | `DynamoDb/BatchExecuteStatementConsistentReadIsBilledPerMember.cs` |
| `dynamodb.batch-execute-statement-contains-on-string-set-fails-only-the-nonmember-slot-rejected` | `8105249` | ported | `DynamoDb/BatchExecuteStatementContainsOnStringSetFailsOnlyTheNonmemberSlotRejected.cs` |
| `dynamodb.batch-execute-statement-count-outside-one-to-25-rejected` | `5861b92` | ported | `DynamoDb/BatchExecuteStatementCountOutsideOneTo25Rejected.cs` |
| `dynamodb.batch-execute-statement-empty-parameters-list-rejected` | `5861b92` | ported | `DynamoDb/BatchExecuteStatementEmptyParametersListRejected.cs` |
| `dynamodb.batch-execute-statement-explicit-none-return-values-omits-item` | `abd0811` | ported | `DynamoDb/BatchExecuteStatementExplicitNoneReturnValuesOmitsItem.cs` |
| `dynamodb.batch-execute-statement-index-qualified-select-rejected-per-slot` | `4df2823` | ported | `DynamoDb/BatchExecuteStatementIndexQualifiedSelectRejectedPerSlot.cs` |
| `dynamodb.batch-execute-statement-malformed-slot-siblings-execute` | `4df2823` | ported | `DynamoDb/BatchExecuteStatementMalformedSlotSiblingsExecute.cs` |
| `dynamodb.batch-execute-statement-map-parameter-key-over-65535-rejected` | `5861b92` | ported | `DynamoDb/BatchExecuteStatementMapParameterKeyOver65535Rejected.cs` |
| `dynamodb.batch-execute-statement-multi-attribute-gsi-select-rejected-per-slot` | `4df2823` | ported | `DynamoDb/BatchExecuteStatementMultiAttributeGsiSelectRejectedPerSlot.cs` |
| `dynamodb.batch-execute-statement-non-key-and-index-key-select-rejected-no-table-name` | `4df2823` | ported | `DynamoDb/BatchExecuteStatementNonKeyAndIndexKeySelectRejectedNoTableName.cs` |
| `dynamodb.batch-execute-statement-or-sort-key-overlap-rejected-per-slot` | `4df2823` | ported | `DynamoDb/BatchExecuteStatementOrSortKeyOverlapRejectedPerSlot.cs` |
| `dynamodb.batch-execute-statement-return-consumed-capacity-enum-rejected` | `4df2823` | ported | `DynamoDb/BatchExecuteStatementReturnConsumedCapacityEnumRejected.cs` |
| `dynamodb.batch-execute-statement-return-values-on-condition-failure-all-new-rejected` | `5861b92` | ported | `DynamoDb/BatchExecuteStatementReturnValuesOnConditionFailureAllNewRejected.cs` |
| `dynamodb.batch-execute-statement-returning-delete-old-and-update-remove-modified-new` | `4df2823` | ported | `DynamoDb/BatchExecuteStatementReturningDeleteOldAndUpdateRemoveModifiedNew.cs` |
| `dynamodb.batch-execute-statement-returning-update-vs-delete-rejected` | `4df2823` | ported | `DynamoDb/BatchExecuteStatementReturningUpdateVsDeleteRejected.cs` |
| `dynamodb.batch-execute-statement-select-absent-key-slot-carries-neither-item-nor-error` | `abd0811` | ported | `DynamoDb/BatchExecuteStatementSelectAbsentKeySlotCarriesNeitherItemNorError.cs` |
| `dynamodb.batch-execute-statement-select-missing-parameter-is-a-slot-error` | `abd0811` | ported | `DynamoDb/BatchExecuteStatementSelectMissingParameterIsASlotError.cs` |
| `dynamodb.batch-execute-statement-set-add-no-error-slot` | `4df2823` | ported | `DynamoDb/BatchExecuteStatementSetAddNoErrorSlot.cs` |
| `dynamodb.batch-execute-statement-throttling-enforced` | `4df2823` | known gap: DynamoDbThroughput | `DynamoDb/BatchExecuteStatementThrottlingEnforced.cs` |
| `dynamodb.batch-execute-statement-update-stored-type-mismatch-is-a-slot-error-rejected` | `abd0811` | ported | `DynamoDb/BatchExecuteStatementUpdateStoredTypeMismatchIsASlotErrorRejected.cs` |
| `dynamodb.batch-get-item-always-reports-unprocessed-keys` | `4df2823` | ported | `DynamoDb/BatchGetItemAlwaysReportsUnprocessedKeys.cs` |
| `dynamodb.batch-get-item-attributes-to-get-name-over-65535-rejected` | `5861b92` | ported | `DynamoDb/BatchGetItemAttributesToGetNameOver65535Rejected.cs` |
| `dynamodb.batch-get-item-consumed-capacity-itemizes-per-table-and-charges-absent-keys` | `abd0811` | ported | `DynamoDb/BatchGetItemConsumedCapacityItemizesPerTableAndChargesAbsentKeys.cs` |
| `dynamodb.batch-get-item-duplicate-keys-rejected` | `4df2823` | ported | `DynamoDb/BatchGetItemDuplicateKeysRejected.cs` |
| `dynamodb.batch-get-item-empty-attributes-to-get-rejected` | `5861b92` | ported | `DynamoDb/BatchGetItemEmptyAttributesToGetRejected.cs` |
| `dynamodb.batch-get-item-expression-and-legacy-parameter-rules` | `4df2823` | ported | `DynamoDb/BatchGetItemExpressionAndLegacyParameterRules.cs` |
| `dynamodb.batch-get-item-expression-attribute-name-over-65535-characters-rejected` | `5861b92` | ported | `DynamoDb/BatchGetItemExpressionAttributeNameOver65535CharactersRejected.cs` |
| `dynamodb.batch-get-item-full-response-at-max-key-count-returns-exact-capacity` | `abd0811` | ported | `DynamoDb/BatchGetItemFullResponseAtMaxKeyCountReturnsExactCapacity.cs` |
| `dynamodb.batch-get-item-key-cap-is-aggregate-across-tables-rejected` | `abd0811` | ported | `DynamoDb/BatchGetItemKeyCapIsAggregateAcrossTablesRejected.cs` |
| `dynamodb.batch-get-item-multi-table-absent-keys-return-empty-list` | `4df2823` | ported | `DynamoDb/BatchGetItemMultiTableAbsentKeysReturnEmptyList.cs` |
| `dynamodb.batch-get-item-over-the-hundred-key-cap-rejected` | `4df2823` | ported | `DynamoDb/BatchGetItemOverTheHundredKeyCapRejected.cs` |
| `dynamodb.batch-get-item-oversized-echoes-consistent-read-in-unprocessed-keys` | `4df2823` | ported | `DynamoDb/BatchGetItemOversizedEchoesConsistentReadInUnprocessedKeys.cs` |
| `dynamodb.batch-get-item-partial-response-capacity-bounded-by-returned-items` | `abd0811` | ported | `DynamoDb/BatchGetItemPartialResponseCapacityBoundedByReturnedItems.cs` |
| `dynamodb.batch-get-item-request-items-over-100-tables-rejected` | `5861b92` | ported | `DynamoDb/BatchGetItemRequestItemsOver100TablesRejected.cs` |
| `dynamodb.batch-get-item-returns-complete-set` | `4df2823` | ported | `DynamoDb/BatchGetItemReturnsCompleteSet.cs` |
| `dynamodb.batch-get-item-rounds-each-item-to-4kb-before-summing` | `4df2823` | ported | `DynamoDb/BatchGetItemRoundsEachItemTo4kbBeforeSumming.cs` |
| `dynamodb.batch-get-item-unknown-table-rejected` | `4df2823` | ported | `DynamoDb/BatchGetItemUnknownTableRejected.cs` |
| `dynamodb.batch-get-item-unprocessed-keys-are-in-storage-and-drain-to-the-exact-set` | `4df2823` | ported | `DynamoDb/BatchGetItemUnprocessedKeysAreInStorageAndDrainToTheExactSet.cs` |
| `dynamodb.batch-get-item-with-no-read-capacity-for-any-key-rejected` | `5861b92` | known gap: DynamoDbThroughput | `DynamoDb/BatchGetItemWithNoReadCapacityForAnyKeyRejected.cs` |
| `dynamodb.batch-get-items` | `4df2823` | ported | `DynamoDb/BatchGetItems.cs` |
| `dynamodb.batch-get-multi-table` | `4df2823` | ported | `DynamoDb/BatchGetMultiTable.cs` |
| `dynamodb.batch-get-unprocessed-keys` | `4df2823` | ported | `DynamoDb/BatchGetUnprocessedKeys.cs` |
| `dynamodb.batch-request-items-key-not-a-table-name-rejected` | `4df2823` | ported | `DynamoDb/BatchRequestItemsKeyNotATableNameRejected.cs` |
| `dynamodb.batch-request-shape-defects-rejected` | `4df2823` | ported | `DynamoDb/BatchRequestShapeDefectsRejected.cs` |
| `dynamodb.batch-return-options-invalid-enum-rejected` | `4df2823` | ported | `DynamoDb/BatchReturnOptionsInvalidEnumRejected.cs` |
| `dynamodb.batch-write-attribute-name-over-65535-bytes-rejected` | `f50b34c` | ported | `DynamoDb/BatchWriteAttributeNameOver65535BytesRejected.cs` |
| `dynamodb.batch-write-duplicate-key-rejected` | `4df2823` | ported | `DynamoDb/BatchWriteDuplicateKeyRejected.cs` |
| `dynamodb.batch-write-identical-put-and-absent-delete-stream-no-record` | `8105249` | ported | `DynamoDb/BatchWriteIdenticalPutAndAbsentDeleteStreamNoRecord.cs` |
| `dynamodb.batch-write-item-aggregate-25-item-limit-spans-every-table-in-the-call` | `abd0811` | ported | `DynamoDb/BatchWriteItemAggregate25ItemLimitSpansEveryTableInTheCall.cs` |
| `dynamodb.batch-write-item-and-delete-item-index-capacity-arms-follow-item-estate` | `4df2823` | known gap: EmulatorBudget | `DynamoDb/BatchWriteItemAndDeleteItemIndexCapacityArmsFollowItemEstate.cs` |
| `dynamodb.batch-write-item-capacity-per-table-entries-include-delete-requests` | `abd0811` | known gap: EmulatorBudget | `DynamoDb/BatchWriteItemCapacityPerTableEntriesIncludeDeleteRequests.cs` |
| `dynamodb.batch-write-item-collection-metrics-list-only-the-lsi-table` | `f50b34c` | ported | `DynamoDb/BatchWriteItemCollectionMetricsListOnlyTheLsiTable.cs` |
| `dynamodb.batch-write-item-delete-of-a-missing-item-still-consumes-a-write-unit` | `4df2823` | ported | `DynamoDb/BatchWriteItemDeleteOfAMissingItemStillConsumesAWriteUnit.cs` |
| `dynamodb.batch-write-item-fresh-5-wcu-table-with-gsi-absorbs-four-concurrent-full-batches` | `f50b34c` | ported | `DynamoDb/BatchWriteItemFresh5WcuTableWithGsiAbsorbsFourConcurrentFullBatches.cs` |
| `dynamodb.batch-write-item-full-batch-accepted` | `4df2823` | ported | `DynamoDb/BatchWriteItemFullBatchAccepted.cs` |
| `dynamodb.batch-write-item-gsi-key-type-mismatch-rejected` | `4df2823` | ported | `DynamoDb/BatchWriteItemGsiKeyTypeMismatchRejected.cs` |
| `dynamodb.batch-write-item-index-capacity-arms-mixed-sparse-lsi-item` | `abd0811` | known gap: EmulatorBudget | `DynamoDb/BatchWriteItemIndexCapacityArmsMixedSparseLsiItem.cs` |
| `dynamodb.batch-write-item-key-defects-message-diverges-from-put-item` | `4df2823` | ported | `DynamoDb/BatchWriteItemKeyDefectsMessageDivergesFromPutItem.cs` |
| `dynamodb.batch-write-item-lowercase-return-item-collection-metrics-rejected` | `5861b92` | ported | `DynamoDb/BatchWriteItemLowercaseReturnItemCollectionMetricsRejected.cs` |
| `dynamodb.batch-write-item-lsi-sort-key-over-1024-bytes-rejected-whole` | `f50b34c` | ported | `DynamoDb/BatchWriteItemLsiSortKeyOver1024BytesRejectedWhole.cs` |
| `dynamodb.batch-write-item-mixed-put-delete` | `4df2823` | ported | `DynamoDb/BatchWriteItemMixedPutDelete.cs` |
| `dynamodb.batch-write-item-multi-table-put-and-delete` | `4df2823` | ported | `DynamoDb/BatchWriteItemMultiTablePutAndDelete.cs` |
| `dynamodb.batch-write-item-multi-table-unknown-table-rejected` | `4df2823` | ported | `DynamoDb/BatchWriteItemMultiTableUnknownTableRejected.cs` |
| `dynamodb.batch-write-item-one-table-keyed-by-name-and-arn-over-25-rejected` | `5861b92` | ported | `DynamoDb/BatchWriteItemOneTableKeyedByNameAndArnOver25Rejected.cs` |
| `dynamodb.batch-write-item-oversized-gsi-partition-key-value-rejected-whole` | `abd0811` | known gap: EmulatorBudget | `DynamoDb/BatchWriteItemOversizedGsiPartitionKeyValueRejectedWhole.cs` |
| `dynamodb.batch-write-item-oversized-item-among-valid-batch-rejected-whole` | `4df2823` | ported | `DynamoDb/BatchWriteItemOversizedItemAmongValidBatchRejectedWhole.cs` |
| `dynamodb.batch-write-item-put-and-delete-for-the-same-key-rejected` | `4df2823` | ported | `DynamoDb/BatchWriteItemPutAndDeleteForTheSameKeyRejected.cs` |
| `dynamodb.batch-write-item-put-request-accepts-32-levels-rejects-33` | `4df2823` | ported | `DynamoDb/BatchWriteItemPutRequestAccepts32LevelsRejects33.cs` |
| `dynamodb.batch-write-item-put-request-condition-expression-not-evaluated` | `763441b` | ported | `DynamoDb/BatchWriteItemPutRequestConditionExpressionNotEvaluated.cs` |
| `dynamodb.batch-write-item-rejects-whole-call-for-one-oversized-nested-put` | `4df2823` | ported | `DynamoDb/BatchWriteItemRejectsWholeCallForOneOversizedNestedPut.cs` |
| `dynamodb.batch-write-item-rounds-each-item-to-1kb-then-sums` | `4df2823` | ported | `DynamoDb/BatchWriteItemRoundsEachItemTo1kbThenSums.cs` |
| `dynamodb.batch-write-item-size-boundary-missing-table` | `abd0811` | ported | `DynamoDb/BatchWriteItemSizeBoundaryMissingTable.cs` |
| `dynamodb.batch-write-item-throttle-accounting-loses-no-key` | `4df2823` | known gap: DynamoDbThroughput | `DynamoDb/BatchWriteItemThrottleAccountingLosesNoKey.cs` |
| `dynamodb.batch-write-item-two-number-attributes-byte-cost-sum-pinned-at-400kb-boundary` | `abd0811` | ported | `DynamoDb/BatchWriteItemTwoNumberAttributesByteCostSumPinnedAt400kbBoundary.cs` |
| `dynamodb.batch-write-item-unprocessed-entries-echo-only-the-throttled-table-rejected` | `8105249` | known gap: DynamoDbThroughput | `DynamoDb/BatchWriteItemUnprocessedEntriesEchoOnlyTheThrottledTableRejected.cs` |
| `dynamodb.batch-write-item-update-request-entry-rejected` | `763441b` | ported | `DynamoDb/BatchWriteItemUpdateRequestEntryRejected.cs` |
| `dynamodb.batch-write-item-vector-of-wrong-dimension-returned-unprocessed` | `8105249` | ported | `DynamoDb/BatchWriteItemVectorOfWrongDimensionReturnedUnprocessed.cs` |
| `dynamodb.batch-write-item-with-no-capacity-left-for-any-item-rejected` | `5861b92` | known gap: DynamoDbThroughput | `DynamoDb/BatchWriteItemWithNoCapacityLeftForAnyItemRejected.cs` |
| `dynamodb.batch-write-over-25-rejected` | `4df2823` | ported | `DynamoDb/BatchWriteOver25Rejected.cs` |
| `dynamodb.batch-write-put-25` | `4df2823` | ported | `DynamoDb/BatchWritePut25.cs` |
| `dynamodb.batch-write-put-request-condition-is-not-honoured-and-item-is-replaced` | `763441b` | ported | `DynamoDb/BatchWritePutRequestConditionIsNotHonouredAndItemIsReplaced.cs` |
| `dynamodb.batch-write-update-request-entry-rejected-and-batch-writes-nothing` | `763441b` | ported | `DynamoDb/BatchWriteUpdateRequestEntryRejectedAndBatchWritesNothing.cs` |
| `dynamodb.batch-writer-flush-with-oversized-put-rejected-earlier-flush-kept` | `8105249` | ported | `DynamoDb/BatchWriterFlushWithOversizedPutRejectedEarlierFlushKept.cs` |
| `dynamodb.batch-writer-overwrite-by-pkeys-applies-last-request-per-named-key` | `8105249` | ported | `DynamoDb/BatchWriterOverwriteByPkeysAppliesLastRequestPerNamedKey.cs` |
| `dynamodb.batch-writer-repeated-key-in-one-flush-rejected-unless-deduplicated` | `f50b34c` | ported | `DynamoDb/BatchWriterRepeatedKeyInOneFlushRejectedUnlessDeduplicated.cs` |
| `dynamodb.batchwriteitem-request-over-16mib-rejected-413-before-auth` | `4df2823` | known gap: DynamoDbAuthentication | `DynamoDb/BatchwriteitemRequestOver16mibRejected413BeforeAuth.cs` |
| `dynamodb.batchwriteitem-requestitems-wrong-json-type-rejected` | `abd0811` | ported | `DynamoDb/BatchwriteitemRequestitemsWrongJsonTypeRejected.cs` |
| `dynamodb.binary-range-key-item-set-and-nested-path-updates-then-table-refuses-reads` | `4df2823` | ported | `DynamoDb/BinaryRangeKeyItemSetAndNestedPathUpdatesThenTableRefusesReads.cs` |
| `dynamodb.binary-sort-key-begins-with-selects-by-byte-prefix` | `5861b92` | ported | `DynamoDb/BinarySortKeyBeginsWithSelectsByBytePrefix.cs` |
| `dynamodb.binary-sort-key-greater-than-excludes-pivot` | `abd0811` | ported | `DynamoDb/BinarySortKeyGreaterThanExcludesPivot.cs` |
| `dynamodb.binary-sort-key-orders-by-unsigned-bytes` | `4df2823` | ported | `DynamoDb/BinarySortKeyOrdersByUnsignedBytes.cs` |
| `dynamodb.bool-and-null-attribute-byte-cost-at-item-size-gate` | `4df2823` | ported | `DynamoDb/BoolAndNullAttributeByteCostAtItemSizeGate.cs` |
| `dynamodb.bulk-operation-usage-meters-table-and-index-bytes-not-consumed-capacity` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-client-token-replay-returns-one-operation` | `abd0811` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-completed-run-lists-with-its-counts-and-items` | `763441b` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-condition-check-failure-report-carries-both-images` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-condition-failures-skip-records-outside-failed-item-count` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-error-only-output-writes-no-condition-failure-report` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-failed-count-leaves-out-unmet-conditions` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-gzip-compressed-input-loads-every-record` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-gzip-input-counts-compressed-bytes` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-gzip-input-round-trips-every-attribute-type` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-insert-only-record-over-existing-item-rejected` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-ion-input-maps-ion-types-to-attribute-types` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-ion-records-land-as-mapped-attribute-types` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-ion-records-land-as-typed-attributes` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-ion-text-input-maps-ion-types-to-attributes` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-keeps-local-and-global-indexes-in-step` | `8105249` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-lowercase-compression-type-rejected` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-max-write-request-units-below-minimum-rejected` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-on-a-table-with-a-replica-rejected` | `8105249` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-output-key-id-with-aes256-rejected` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-per-record-conditions-skip-without-counting-a-failure` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-reaches-completed-and-completed-with-errors` | `763441b` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-record-with-undefined-condition-value-rejected` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-uncompressed-object-under-gzip-declaration-rejected` | `8105249` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-unconditional-record-replaces-the-whole-item` | `8105249` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-undefined-condition-token-record-rejected` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-under-table-policy-deny-rejected` | `8105249` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-unknown-output-type-rejected` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-unknown-performance-tier-rejected` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-unknown-record-field-stops-its-object-rejected` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-unmet-record-condition-skips-the-write-rejected` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-while-index-backfills-rejected` | `8105249` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-without-performance-tier-runs-at-standard` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-without-table-bulk-put-grant-rejected` | `8105249` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-wrong-index-key-type-record-rejected` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-wrong-key-type-record-rejected` | `763441b` | not ported | S3 (exports and imports) |
| `dynamodb.bulk-put-items-zstd-framed-input-loads-every-record` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.cancel-bulk-operation-in-terminal-state-is-refused` | `763441b` | not ported | S3 (exports and imports) |
| `dynamodb.cancel-bulk-put-items-keeps-rows-written-before-the-cancel` | `8105249` | not ported | S3 (exports and imports) |
| `dynamodb.cancel-bulk-put-items-reaches-cancelled` | `763441b` | not ported | S3 (exports and imports) |
| `dynamodb.cancelled-transaction-rejected-and-streams-no-record-for-its-put` | `8105249` | ported | `DynamoDb/CancelledTransactionRejectedAndStreamsNoRecordForItsPut.cs` |
| `dynamodb.capacity-mode-switches-both-ways` | `4df2823` | ported | `DynamoDb/CapacityModeSwitchesBothWays.cs` |
| `dynamodb.cli-create-sdk-read-dynamodb` | `4df2823` | ported | `DynamoDb/CliCreateSdkReadDynamodb.cs` |
| `dynamodb.cli-dynamodb-get-nonexistent-table-error` | `4df2823` | ported | `DynamoDb/CliDynamodbGetNonexistentTableError.cs` |
| `dynamodb.cli-dynamodb-put-get-item` | `4df2823` | ported | `DynamoDb/CliDynamodbPutGetItem.cs` |
| `dynamodb.cli-query-nested-extraction` | `4df2823` | ported | `DynamoDb/CliQueryNestedExtraction.cs` |
| `dynamodb.composite-gsi-omits-item-missing-only-the-sort-key` | `4df2823` | ported | `DynamoDb/CompositeGsiOmitsItemMissingOnlyTheSortKey.cs` |
| `dynamodb.conc-ddb-optimistic-cancelled-token-is-not-burned` | `4df2823` | ported | `DynamoDb/ConcDdbOptimisticCancelledTokenIsNotBurned.cs` |
| `dynamodb.conc-ddb-optimistic-delete-race-losers-see-no-item` | `4df2823` | ported | `DynamoDb/ConcDdbOptimisticDeleteRaceLosersSeeNoItem.cs` |
| `dynamodb.conc-ddb-optimistic-loser-all-old-is-winner-post-image-rejected` | `4df2823` | ported | `DynamoDb/ConcDdbOptimisticLoserAllOldIsWinnerPostImageRejected.cs` |
| `dynamodb.conc-ddb-optimistic-put-race-winner-payload-intact` | `4df2823` | ported | `DynamoDb/ConcDdbOptimisticPutRaceWinnerPayloadIntact.cs` |
| `dynamodb.conc-ddb-optimistic-token-fingerprint-covers-return-options-rejected` | `4df2823` | ported | `DynamoDb/ConcDdbOptimisticTokenFingerprintCoversReturnOptionsRejected.cs` |
| `dynamodb.conc-ddb-optimistic-transact-check-and-update-same-key-rejected` | `4df2823` | ported | `DynamoDb/ConcDdbOptimisticTransactCheckAndUpdateSameKeyRejected.cs` |
| `dynamodb.conc-ddb-optimistic-transact-race-cancelled-leaves-no-partial-write` | `4df2823` | ported | `DynamoDb/ConcDdbOptimisticTransactRaceCancelledLeavesNoPartialWrite.cs` |
| `dynamodb.conc-ddb-optimistic-version-race-one-winner-per-round` | `4df2823` | ported | `DynamoDb/ConcDdbOptimisticVersionRaceOneWinnerPerRound.cs` |
| `dynamodb.concurrent-add-put-interleave-final-counter-matches-last-add` | `abd0811` | ported | `DynamoDb/ConcurrentAddPutInterleaveFinalCounterMatchesLastAdd.cs` |
| `dynamodb.concurrent-add-returns-exact-permutation-of-counter-values` | `abd0811` | ported | `DynamoDb/ConcurrentAddReturnsExactPermutationOfCounterValues.cs` |
| `dynamodb.concurrent-conditional-put-distinct-writers-winner-matches-read` | `abd0811` | ported | `DynamoDb/ConcurrentConditionalPutDistinctWritersWinnerMatchesRead.cs` |
| `dynamodb.concurrent-create-backup-duplicate-name-accepted` | `4df2823` | ported | `DynamoDb/ConcurrentCreateBackupDuplicateNameAccepted.cs` |
| `dynamodb.concurrent-create-table-single-winner` | `4df2823` | ported | `DynamoDb/ConcurrentCreateTableSingleWinner.cs` |
| `dynamodb.concurrent-delete-backup-single-winner` | `4df2823` | ported | `DynamoDb/ConcurrentDeleteBackupSingleWinner.cs` |
| `dynamodb.concurrent-disjoint-nested-map-sets-all-land` | `4df2823` | ported | `DynamoDb/ConcurrentDisjointNestedMapSetsAllLand.cs` |
| `dynamodb.concurrent-global-table-replica-update-consistency` | `4df2823` | ported | `DynamoDb/ConcurrentGlobalTableReplicaUpdateConsistency.cs` |
| `dynamodb.concurrent-if-not-exists-counter-seeds-an-absent-item-once` | `8105249` | ported | `DynamoDb/ConcurrentIfNotExistsCounterSeedsAnAbsentItemOnce.cs` |
| `dynamodb.concurrent-put-item-last-writer-wins-without-condition` | `4df2823` | ported | `DynamoDb/ConcurrentPutItemLastWriterWinsWithoutCondition.cs` |
| `dynamodb.concurrent-table-replica-auto-scaling-race-no-corruption` | `4df2823` | not ported | Application Auto Scaling |
| `dynamodb.concurrent-tag-resource-no-lost-tags` | `4df2823` | ported | `DynamoDb/ConcurrentTagResourceNoLostTags.cs` |
| `dynamodb.concurrent-unconditional-list-append-loses-no-element` | `4df2823` | ported | `DynamoDb/ConcurrentUnconditionalListAppendLosesNoElement.cs` |
| `dynamodb.condition-and-or-not` | `4df2823` | ported | `DynamoDb/ConditionAndOrNot.cs` |
| `dynamodb.condition-attribute-exists` | `4df2823` | ported | `DynamoDb/ConditionAttributeExists.cs` |
| `dynamodb.condition-attribute-not-exists` | `4df2823` | ported | `DynamoDb/ConditionAttributeNotExists.cs` |
| `dynamodb.condition-attribute-type-gates-the-write` | `4df2823` | ported | `DynamoDb/ConditionAttributeTypeGatesTheWrite.cs` |
| `dynamodb.condition-attribute-type-names-on-update-item` | `abd0811` | ported | `DynamoDb/ConditionAttributeTypeNamesOnUpdateItem.cs` |
| `dynamodb.condition-between-null-operand-rejected` | `5861b92` | ported | `DynamoDb/ConditionBetweenNullOperandRejected.cs` |
| `dynamodb.condition-between-number-set-operand-rejected` | `5861b92` | ported | `DynamoDb/ConditionBetweenNumberSetOperandRejected.cs` |
| `dynamodb.condition-builder-key-and-attr-expressions-select-matching-items` | `f50b34c` | ported | `DynamoDb/ConditionBuilderKeyAndAttrExpressionsSelectMatchingItems.cs` |
| `dynamodb.condition-comparison-operators` | `4df2823` | ported | `DynamoDb/ConditionComparisonOperators.cs` |
| `dynamodb.condition-contains-list-map-ns-bs-membership-on-update-item` | `abd0811` | ported | `DynamoDb/ConditionContainsListMapNsBsMembershipOnUpdateItem.cs` |
| `dynamodb.condition-contains-list-matches-element-by-type-and-number-value` | `5861b92` | ported | `DynamoDb/ConditionContainsListMatchesElementByTypeAndNumberValue.cs` |
| `dynamodb.condition-contains-on-string-is-case-sensitive-for-update` | `abd0811` | ported | `DynamoDb/ConditionContainsOnStringIsCaseSensitiveForUpdate.cs` |
| `dynamodb.condition-contains-set-element-gates-update-and-delete` | `4df2823` | ported | `DynamoDb/ConditionContainsSetElementGatesUpdateAndDelete.cs` |
| `dynamodb.condition-expression-contains-same-path-and-between-reversed-rejected` | `4df2823` | ported | `DynamoDb/ConditionExpressionContainsSamePathAndBetweenReversedRejected.cs` |
| `dynamodb.condition-expression-gt-begins-with-in-as-put-item-condition` | `abd0811` | ported | `DynamoDb/ConditionExpressionGtBeginsWithInAsPutItemCondition.cs` |
| `dynamodb.condition-nested-document-paths-that-hold-apply-the-write` | `4df2823` | ported | `DynamoDb/ConditionNestedDocumentPathsThatHoldApplyTheWrite.cs` |
| `dynamodb.condition-nested-path-type-mismatch-fails-the-condition` | `4df2823` | ported | `DynamoDb/ConditionNestedPathTypeMismatchFailsTheCondition.cs` |
| `dynamodb.condition-non-orderable-path-and-size-of-unsupported-type-evaluate-false` | `4df2823` | ported | `DynamoDb/ConditionNonOrderablePathAndSizeOfUnsupportedTypeEvaluateFalse.cs` |
| `dynamodb.condition-on-missing-item` | `4df2823` | ported | `DynamoDb/ConditionOnMissingItem.cs` |
| `dynamodb.condition-ordering-comparison-non-orderable-literal-rejected` | `4df2823` | ported | `DynamoDb/ConditionOrderingComparisonNonOrderableLiteralRejected.cs` |
| `dynamodb.condition-size-counts-string-length-not-bytes` | `4df2823` | ported | `DynamoDb/ConditionSizeCountsStringLengthNotBytes.cs` |
| `dynamodb.condition-size-of-multibyte-string-counts-utf16-units` | `5861b92` | ported | `DynamoDb/ConditionSizeOfMultibyteStringCountsUtf16Units.cs` |
| `dynamodb.conditional-check-failed-requests-metric-counts-only-the-failures` | `4df2823` | not ported | CloudWatch metrics |
| `dynamodb.conditional-put-of-numerically-equal-key-rejected` | `8105249` | ported | `DynamoDb/ConditionalPutOfNumericallyEqualKeyRejected.cs` |
| `dynamodb.conditionaloperator-enum-error-precedes-nesting-depth-in-legacy-expected` | `4df2823` | ported | `DynamoDb/ConditionaloperatorEnumErrorPrecedesNestingDepthInLegacyExpected.cs` |
| `dynamodb.confirmed-self-lockout-policy-refuses-the-callers-next-policy-put-rejected` | `8105249` | ported | `DynamoDb/ConfirmedSelfLockoutPolicyRefusesTheCallersNextPolicyPutRejected.cs` |
| `dynamodb.consistent-scan-pages-hold-writes-just-made-and-omit-a-refused-conditional-write` | `5861b92` | ported | `DynamoDb/ConsistentScanPagesHoldWritesJustMadeAndOmitARefusedConditionalWrite.cs` |
| `dynamodb.consistent-scan-resumed-after-writes-between-pages-reflects-them-and-not-a-refused-one` | `f50b34c` | ported | `DynamoDb/ConsistentScanResumedAfterWritesBetweenPagesReflectsThemAndNotARefusedOne.cs` |
| `dynamodb.consumed-capacity-binary-attribute-counts-raw-bytes-not-base64` | `4df2823` | ported | `DynamoDb/ConsumedCapacityBinaryAttributeCountsRawBytesNotBase64.cs` |
| `dynamodb.consumed-capacity-byte-exact-4096-boundary-with-mixed-type-item` | `4df2823` | ported | `DynamoDb/ConsumedCapacityByteExact4096BoundaryWithMixedTypeItem.cs` |
| `dynamodb.consumed-capacity-halves-for-eventually-consistent-read` | `4df2823` | ported | `DynamoDb/ConsumedCapacityHalvesForEventuallyConsistentRead.cs` |
| `dynamodb.consumed-capacity-indexes-breakdown` | `4df2823` | ported | `DynamoDb/ConsumedCapacityIndexesBreakdown.cs` |
| `dynamodb.consumed-capacity-indexes-breakdown-sums-base-plus-lsi-writes` | `4df2823` | ported | `DynamoDb/ConsumedCapacityIndexesBreakdownSumsBasePlusLsiWrites.cs` |
| `dynamodb.consumed-capacity-indexes-breakdown-sums-to-total-over-lsi-fanout` | `4df2823` | ported | `DynamoDb/ConsumedCapacityIndexesBreakdownSumsToTotalOverLsiFanout.cs` |
| `dynamodb.consumed-capacity-rounds-reads-to-4kb-boundaries` | `4df2823` | ported | `DynamoDb/ConsumedCapacityRoundsReadsTo4kbBoundaries.cs` |
| `dynamodb.contributor-insights-disable-while-enabling-rejected` | `4df2823` | ported | `DynamoDb/ContributorInsightsDisableWhileEnablingRejected.cs` |
| `dynamodb.contributor-insights-enable-describe-list` | `4df2823` | ported | `DynamoDb/ContributorInsightsEnableDescribeList.cs` |
| `dynamodb.contributor-insights-lifecycle` | `4df2823` | ported | `DynamoDb/ContributorInsightsLifecycle.cs` |
| `dynamodb.contributor-insights-not-found` | `4df2823` | ported | `DynamoDb/ContributorInsightsNotFound.cs` |
| `dynamodb.create-backup-name-length-bounds-rejected` | `5861b92` | ported | `DynamoDb/CreateBackupNameLengthBoundsRejected.cs` |
| `dynamodb.create-backup-name-outside-pattern-rejected` | `5861b92` | ported | `DynamoDb/CreateBackupNameOutsidePatternRejected.cs` |
| `dynamodb.create-backup-nonexistent-table` | `4df2823` | ported | `DynamoDb/CreateBackupNonexistentTable.cs` |
| `dynamodb.create-backup-table-name-length-bounds-rejected` | `5861b92` | ported | `DynamoDb/CreateBackupTableNameLengthBoundsRejected.cs` |
| `dynamodb.create-describe-delete` | `4df2823` | ported | `DynamoDb/CreateDescribeDelete.cs` |
| `dynamodb.create-global-table-already-exists-rejected` | `4df2823` | ported | `DynamoDb/CreateGlobalTableAlreadyExistsRejected.cs` |
| `dynamodb.create-table-attribute-name-over-255-chars-rejected` | `abd0811` | ported | `DynamoDb/CreateTableAttributeNameOver255CharsRejected.cs` |
| `dynamodb.create-table-billing-mode-outside-enum-rejected` | `5861b92` | ported | `DynamoDb/CreateTableBillingModeOutsideEnumRejected.cs` |
| `dynamodb.create-table-bool-key-attribute-type-rejected` | `5861b92` | ported | `DynamoDb/CreateTableBoolKeyAttributeTypeRejected.cs` |
| `dynamodb.create-table-duplicate-by-arn-rejected` | `5861b92` | ported | `DynamoDb/CreateTableDuplicateByArnRejected.cs` |
| `dynamodb.create-table-exceeds-limit-rejected` | `4df2823` | ported | `DynamoDb/CreateTableExceedsLimitRejected.cs` |
| `dynamodb.create-table-gsi-and-lsi-sharing-index-name-rejected` | `5861b92` | ported | `DynamoDb/CreateTableGsiAndLsiSharingIndexNameRejected.cs` |
| `dynamodb.create-table-gsi-include-over-twenty-non-key-attributes-rejected` | `5861b92` | ported | `DynamoDb/CreateTableGsiIncludeOverTwentyNonKeyAttributesRejected.cs` |
| `dynamodb.create-table-gsi-key-not-in-attribute-definitions-rejected` | `4df2823` | ported | `DynamoDb/CreateTableGsiKeyNotInAttributeDefinitionsRejected.cs` |
| `dynamodb.create-table-gsi-key-schema-hash-after-range-rejected` | `4df2823` | ported | `DynamoDb/CreateTableGsiKeySchemaHashAfterRangeRejected.cs` |
| `dynamodb.create-table-gsi-key-type-outside-enum-rejected` | `5861b92` | ported | `DynamoDb/CreateTableGsiKeyTypeOutsideEnumRejected.cs` |
| `dynamodb.create-table-gsi-read-capacity-zero-rejected` | `5861b92` | ported | `DynamoDb/CreateTableGsiReadCapacityZeroRejected.cs` |
| `dynamodb.create-table-index-warm-throughput-below-initial-rejected` | `8105249` | ported | `DynamoDb/CreateTableIndexWarmThroughputBelowInitialRejected.cs` |
| `dynamodb.create-table-invalid-key-schema-fails` | `4df2823` | ported | `DynamoDb/CreateTableInvalidKeySchemaFails.cs` |
| `dynamodb.create-table-key-type-outside-enum-rejected` | `5861b92` | ported | `DynamoDb/CreateTableKeyTypeOutsideEnumRejected.cs` |
| `dynamodb.create-table-keys-only-gsi-with-non-key-attributes-rejected` | `4df2823` | ported | `DynamoDb/CreateTableKeysOnlyGsiWithNonKeyAttributesRejected.cs` |
| `dynamodb.create-table-lsi-hash-key-differs-from-table-hash-key-rejected` | `4df2823` | ported | `DynamoDb/CreateTableLsiHashKeyDiffersFromTableHashKeyRejected.cs` |
| `dynamodb.create-table-lsi-key-type-outside-enum-rejected` | `5861b92` | ported | `DynamoDb/CreateTableLsiKeyTypeOutsideEnumRejected.cs` |
| `dynamodb.create-table-lsi-projection-type-outside-enum-rejected` | `5861b92` | ported | `DynamoDb/CreateTableLsiProjectionTypeOutsideEnumRejected.cs` |
| `dynamodb.create-table-lsi-sort-key-not-in-attribute-definitions-rejected` | `4df2823` | ported | `DynamoDb/CreateTableLsiSortKeyNotInAttributeDefinitionsRejected.cs` |
| `dynamodb.create-table-lsi-without-range-key` | `4df2823` | ported | `DynamoDb/CreateTableLsiWithoutRangeKey.cs` |
| `dynamodb.create-table-on-demand-throughput-below-minimum-rejected` | `4df2823` | ported | `DynamoDb/CreateTableOnDemandThroughputBelowMinimumRejected.cs` |
| `dynamodb.create-table-provisioned-without-throughput` | `4df2823` | ported | `DynamoDb/CreateTableProvisionedWithoutThroughput.cs` |
| `dynamodb.create-table-read-capacity-below-one-rejected` | `5861b92` | ported | `DynamoDb/CreateTableReadCapacityBelowOneRejected.cs` |
| `dynamodb.create-table-rejects-invalid-table-class-value` | `4df2823` | ported | `DynamoDb/CreateTableRejectsInvalidTableClassValue.cs` |
| `dynamodb.create-table-rejects-malformed-requests` | `4df2823` | ported | `DynamoDb/CreateTableRejectsMalformedRequests.cs` |
| `dynamodb.create-table-rejects-provisioned-throughput-above-the-per-table-quota` | `abd0811` | ported | `DynamoDb/CreateTableRejectsProvisionedThroughputAboveThePerTableQuota.cs` |
| `dynamodb.create-table-settings-replication-enabled-reads-back-until-update-disables-it` | `8105249` | ported | `DynamoDb/CreateTableSettingsReplicationEnabledReadsBackUntilUpdateDisablesIt.cs` |
| `dynamodb.create-table-sse-enabled-without-kms-key-uses-aws-managed-key` | `4df2823` | not ported | KMS keys |
| `dynamodb.create-table-sse-type-outside-enum-rejected` | `5861b92` | ported | `DynamoDb/CreateTableSseTypeOutsideEnumRejected.cs` |
| `dynamodb.create-table-stream-enabled-without-a-view-type-rejected` | `abd0811` | ported | `DynamoDb/CreateTableStreamEnabledWithoutAViewTypeRejected.cs` |
| `dynamodb.create-table-table-class-reported-at-create-and-describe` | `4df2823` | ported | `DynamoDb/CreateTableTableClassReportedAtCreateAndDescribe.cs` |
| `dynamodb.create-table-tablename-wrong-type-rejected` | `abd0811` | ported | `DynamoDb/CreateTableTablenameWrongTypeRejected.cs` |
| `dynamodb.create-table-tag-value-over-256-characters-rejected` | `5861b92` | ported | `DynamoDb/CreateTableTagValueOver256CharactersRejected.cs` |
| `dynamodb.create-table-throughput-validation-precedes-keyschema-validation` | `abd0811` | ported | `DynamoDb/CreateTableThroughputValidationPrecedesKeyschemaValidation.cs` |
| `dynamodb.create-table-unknown-stream-view-type-rejected` | `5861b92` | ported | `DynamoDb/CreateTableUnknownStreamViewTypeRejected.cs` |
| `dynamodb.create-table-unused-attribute-definitions` | `4df2823` | ported | `DynamoDb/CreateTableUnusedAttributeDefinitions.cs` |
| `dynamodb.create-table-vector-index-empty-search-schema-rejected` | `5861b92` | ported | `DynamoDb/CreateTableVectorIndexEmptySearchSchemaRejected.cs` |
| `dynamodb.create-table-vector-index-include-projection-requires-non-key-attributes-rejected` | `4df2823` | ported | `DynamoDb/CreateTableVectorIndexIncludeProjectionRequiresNonKeyAttributesRejected.cs` |
| `dynamodb.create-table-vector-index-twenty-include-names-rejected` | `5861b92` | ported | `DynamoDb/CreateTableVectorIndexTwentyIncludeNamesRejected.cs` |
| `dynamodb.create-table-vector-index-two-hash-search-schema-elements-rejected` | `4df2823` | ported | `DynamoDb/CreateTableVectorIndexTwoHashSearchSchemaElementsRejected.cs` |
| `dynamodb.create-table-vector-index-validation-rejected` | `4df2823` | ported | `DynamoDb/CreateTableVectorIndexValidationRejected.cs` |
| `dynamodb.create-table-vector-search-schema-unknown-element-type-rejected` | `5861b92` | ported | `DynamoDb/CreateTableVectorSearchSchemaUnknownElementTypeRejected.cs` |
| `dynamodb.create-table-with-gsi` | `4df2823` | ported | `DynamoDb/CreateTableWithGsi.cs` |
| `dynamodb.create-table-with-lsi` | `4df2823` | ported | `DynamoDb/CreateTableWithLsi.cs` |
| `dynamodb.create-table-with-six-local-secondary-indexes-rejected` | `4df2823` | ported | `DynamoDb/CreateTableWithSixLocalSecondaryIndexesRejected.cs` |
| `dynamodb.create-table-with-vector-index-is-described-back` | `4df2823` | ported | `DynamoDb/CreateTableWithVectorIndexIsDescribedBack.cs` |
| `dynamodb.create-table-zero-write-capacity-rejected` | `5861b92` | ported | `DynamoDb/CreateTableZeroWriteCapacityRejected.cs` |
| `dynamodb.ddb-eventual-and-strong-read-are-two-different-reads` | `4df2823` | ported | `DynamoDb/DdbEventualAndStrongReadAreTwoDifferentReads.cs` |
| `dynamodb.ddb-execute-statement-and-transaction-against-absent-table` | `4df2823` | ported | `DynamoDb/DdbExecuteStatementAndTransactionAgainstAbsentTable.cs` |
| `dynamodb.ddb-frc-absent-null-and-string-typed-values-never-satisfy-the-filter` | `5861b92` | ported | `DynamoDb/DdbFrcAbsentNullAndStringTypedValuesNeverSatisfyTheFilter.cs` |
| `dynamodb.ddb-frc-batch-write-with-an-empty-gsi-key-rejected-whole` | `5861b92` | ported | `DynamoDb/DdbFrcBatchWriteWithAnEmptyGsiKeyRejectedWhole.cs` |
| `dynamodb.ddb-frc-begins-with-and-contains-the-empty-string-match-every-tag` | `5861b92` | ported | `DynamoDb/DdbFrcBeginsWithAndContainsTheEmptyStringMatchEveryTag.cs` |
| `dynamodb.ddb-frc-between-is-inclusive-on-both-numeric-bounds` | `5861b92` | ported | `DynamoDb/DdbFrcBetweenIsInclusiveOnBothNumericBounds.cs` |
| `dynamodb.ddb-frc-cli-select-count-query-prints-the-count` | `5861b92` | ported | `DynamoDb/DdbFrcCliSelectCountQueryPrintsTheCount.cs` |
| `dynamodb.ddb-frc-composite-filter-select-count-reports-two-of-three` | `5861b92` | ported | `DynamoDb/DdbFrcCompositeFilterSelectCountReportsTwoOfThree.cs` |
| `dynamodb.ddb-frc-conditional-put-against-an-empty-tag-rejected` | `5861b92` | ported | `DynamoDb/DdbFrcConditionalPutAgainstAnEmptyTagRejected.cs` |
| `dynamodb.ddb-frc-cross-type-string-operand-eq-empty-ne-everything` | `4df2823` | ported | `DynamoDb/DdbFrcCrossTypeStringOperandEqEmptyNeEverything.cs` |
| `dynamodb.ddb-frc-empty-filter-expression-rejected` | `5861b92` | ported | `DynamoDb/DdbFrcEmptyFilterExpressionRejected.cs` |
| `dynamodb.ddb-frc-empty-string-equality-partitions-the-table` | `5861b92` | ported | `DynamoDb/DdbFrcEmptyStringEqualityPartitionsTheTable.cs` |
| `dynamodb.ddb-frc-empty-string-gsi-key-on-put-rejected` | `5861b92` | ported | `DynamoDb/DdbFrcEmptyStringGsiKeyOnPutRejected.cs` |
| `dynamodb.ddb-frc-empty-string-nested-in-a-list-or-map-matches-only-by-document-path` | `5861b92` | ported | `DynamoDb/DdbFrcEmptyStringNestedInAListOrMapMatchesOnlyByDocumentPath.cs` |
| `dynamodb.ddb-frc-empty-string-tag-round-trips-as-an-empty-string` | `5861b92` | ported | `DynamoDb/DdbFrcEmptyStringTagRoundTripsAsAnEmptyString.cs` |
| `dynamodb.ddb-frc-fractional-and-negative-resolved-at-compare-numerically` | `5861b92` | ported | `DynamoDb/DdbFrcFractionalAndNegativeResolvedAtCompareNumerically.cs` |
| `dynamodb.ddb-frc-legacy-scan-filter-reaches-the-same-count` | `5861b92` | ported | `DynamoDb/DdbFrcLegacyScanFilterReachesTheSameCount.cs` |
| `dynamodb.ddb-frc-limit-one-pages-sum-to-the-filtered-count` | `5861b92` | ported | `DynamoDb/DdbFrcLimitOnePagesSumToTheFilteredCount.cs` |
| `dynamodb.ddb-frc-negated-filter-is-the-exact-complement` | `5861b92` | ported | `DynamoDb/DdbFrcNegatedFilterIsTheExactComplement.cs` |
| `dynamodb.ddb-frc-non-numeric-number-operand-rejected` | `5861b92` | ported | `DynamoDb/DdbFrcNonNumericNumberOperandRejected.cs` |
| `dynamodb.ddb-frc-number-comparison-is-numeric-and-type-strict` | `5861b92` | ported | `DynamoDb/DdbFrcNumberComparisonIsNumericAndTypeStrict.cs` |
| `dynamodb.ddb-frc-parallel-scan-segments-paged-with-limit-one-resume-inside-their-own-segment` | `5861b92` | ported | `DynamoDb/DdbFrcParallelScanSegmentsPagedWithLimitOneResumeInsideTheirOwnSegment.cs` |
| `dynamodb.ddb-frc-partiql-select-matches-the-filtered-scan` | `5861b92` | ported | `DynamoDb/DdbFrcPartiqlSelectMatchesTheFilteredScan.cs` |
| `dynamodb.ddb-frc-reseeding-after-an-update-reverts-the-record-and-drops-the-added-attribute` | `5861b92` | ported | `DynamoDb/DdbFrcReseedingAfterAnUpdateRevertsTheRecordAndDropsTheAddedAttribute.cs` |
| `dynamodb.ddb-frc-seeded-table-declares-only-its-hash-key` | `5861b92` | ported | `DynamoDb/DdbFrcSeededTableDeclaresOnlyItsHashKey.cs` |
| `dynamodb.ddb-frc-size-of-the-empty-tag-is-zero` | `5861b92` | ported | `DynamoDb/DdbFrcSizeOfTheEmptyTagIsZero.cs` |
| `dynamodb.ddb-frc-specific-attributes-without-a-projection-rejected` | `5861b92` | ported | `DynamoDb/DdbFrcSpecificAttributesWithoutAProjectionRejected.cs` |
| `dynamodb.ddb-frc-undefined-expression-attribute-value-rejected` | `5861b92` | ported | `DynamoDb/DdbFrcUndefinedExpressionAttributeValueRejected.cs` |
| `dynamodb.ddb-frc-unused-expression-attribute-value-rejected` | `5861b92` | ported | `DynamoDb/DdbFrcUnusedExpressionAttributeValueRejected.cs` |
| `dynamodb.ddb-frc-update-item-setting-a-gsi-key-to-the-empty-string-rejected` | `5861b92` | ported | `DynamoDb/DdbFrcUpdateItemSettingAGsiKeyToTheEmptyStringRejected.cs` |
| `dynamodb.ddb-frc-updating-the-records-moves-them-across-the-count` | `5861b92` | ported | `DynamoDb/DdbFrcUpdatingTheRecordsMovesThemAcrossTheCount.cs` |
| `dynamodb.ddb-gsi-batch-get-item-resolves-every-composite-key` | `5861b92` | ported | `DynamoDb/DdbGsiBatchGetItemResolvesEveryCompositeKey.cs` |
| `dynamodb.ddb-gsi-composite-index-sort-key-narrows-within-the-partition` | `5861b92` | ported | `DynamoDb/DdbGsiCompositeIndexSortKeyNarrowsWithinThePartition.cs` |
| `dynamodb.ddb-gsi-create-and-delete-paired-in-one-update-rejected` | `5861b92` | ported | `DynamoDb/DdbGsiCreateAndDeletePairedInOneUpdateRejected.cs` |
| `dynamodb.ddb-gsi-create-table-with-an-undeclared-index-key-rejected` | `5861b92` | ported | `DynamoDb/DdbGsiCreateTableWithAnUndeclaredIndexKeyRejected.cs` |
| `dynamodb.ddb-gsi-index-arns-and-throughput-are-derived-per-index` | `5861b92` | ported | `DynamoDb/DdbGsiIndexArnsAndThroughputAreDerivedPerIndex.cs` |
| `dynamodb.ddb-gsi-index-query-and-filtered-scan-agree-on-the-item-and-differ-on-cost` | `5861b92` | ported | `DynamoDb/DdbGsiIndexQueryAndFilteredScanAgreeOnTheItemAndDifferOnCost.cs` |
| `dynamodb.ddb-gsi-numeric-sort-key-orders-and-ranges-numerically` | `5861b92` | ported | `DynamoDb/DdbGsiNumericSortKeyOrdersAndRangesNumerically.cs` |
| `dynamodb.ddb-gsi-one-write-propagates-to-all-six-indexes` | `5861b92` | ported | `DynamoDb/DdbGsiOneWritePropagatesToAllSixIndexes.cs` |
| `dynamodb.ddb-gsi-parallel-scan-segments-partition-the-index-exactly` | `5861b92` | ported | `DynamoDb/DdbGsiParallelScanSegmentsPartitionTheIndexExactly.cs` |
| `dynamodb.ddb-gsi-put-item-loop-reaches-the-same-estate-as-batch-write-item` | `5861b92` | ported | `DynamoDb/DdbGsiPutItemLoopReachesTheSameEstateAsBatchWriteItem.cs` |
| `dynamodb.ddb-gsi-query-by-partition-key-returns-the-whole-record` | `5861b92` | ported | `DynamoDb/DdbGsiQueryByPartitionKeyReturnsTheWholeRecord.cs` |
| `dynamodb.ddb-gsi-query-naming-an-absent-index-rejected` | `5861b92` | ported | `DynamoDb/DdbGsiQueryNamingAnAbsentIndexRejected.cs` |
| `dynamodb.ddb-gsi-query-omitting-the-index-partition-key-rejected` | `5861b92` | ported | `DynamoDb/DdbGsiQueryOmittingTheIndexPartitionKeyRejected.cs` |
| `dynamodb.ddb-gsi-query-on-numeric-index-key-with-a-string-value-rejected` | `5861b92` | ported | `DynamoDb/DdbGsiQueryOnNumericIndexKeyWithAStringValueRejected.cs` |
| `dynamodb.ddb-gsi-reseeding-a-row-without-its-assignee-withdraws-it-from-that-index-only` | `5861b92` | ported | `DynamoDb/DdbGsiReseedingARowWithoutItsAssigneeWithdrawsItFromThatIndexOnly.cs` |
| `dynamodb.ddb-gsi-scan-pagination-follows-the-composite-last-evaluated-key` | `5861b92` | ported | `DynamoDb/DdbGsiScanPaginationFollowsTheCompositeLastEvaluatedKey.cs` |
| `dynamodb.ddb-gsi-scan-total-segments-above-one-million-rejected` | `5861b92` | ported | `DynamoDb/DdbGsiScanTotalSegmentsAboveOneMillionRejected.cs` |
| `dynamodb.ddb-gsi-select-count-scan-from-a-cursor-missing-its-sort-key-rejected` | `5861b92` | ported | `DynamoDb/DdbGsiSelectCountScanFromACursorMissingItsSortKeyRejected.cs` |
| `dynamodb.ddb-gsi-six-index-table-round-trip` | `5861b92` | ported | `DynamoDb/DdbGsiSixIndexTableRoundTrip.cs` |
| `dynamodb.ddb-gsi-table-defaults-applied-and-undeclared-blocks-absent` | `5861b92` | ported | `DynamoDb/DdbGsiTableDefaultsAppliedAndUndeclaredBlocksAbsent.cs` |
| `dynamodb.ddb-gsi-two-indexes-share-one-attribute-in-different-roles` | `5861b92` | ported | `DynamoDb/DdbGsiTwoIndexesShareOneAttributeInDifferentRoles.cs` |
| `dynamodb.ddb-ltr-delete-and-put-in-the-wrong-region-rejected` | `5861b92` | ported | `DynamoDb/DdbLtrDeleteAndPutInTheWrongRegionRejected.cs` |
| `dynamodb.ddb-ltr-deleted-table-reports-deleting-then-leaves-the-inventory` | `5861b92` | ported | `DynamoDb/DdbLtrDeletedTableReportsDeletingThenLeavesTheInventory.cs` |
| `dynamodb.ddb-ltr-describe-by-arn-resolves-the-same-table-as-by-name` | `5861b92` | ported | `DynamoDb/DdbLtrDescribeByArnResolvesTheSameTableAsByName.cs` |
| `dynamodb.ddb-ltr-describe-table-with-another-regions-arn-rejected` | `5861b92` | ported | `DynamoDb/DdbLtrDescribeTableWithAnotherRegionsArnRejected.cs` |
| `dynamodb.ddb-ltr-duplicate-table-name-in-one-region-rejected` | `5861b92` | ported | `DynamoDb/DdbLtrDuplicateTableNameInOneRegionRejected.cs` |
| `dynamodb.ddb-ltr-exclusive-start-at-an-absent-name-resumes-after-it` | `5861b92` | ported | `DynamoDb/DdbLtrExclusiveStartAtAnAbsentNameResumesAfterIt.cs` |
| `dynamodb.ddb-ltr-fresh-table-omits-increase-and-decrease-timestamps` | `4df2823` | ported | `DynamoDb/DdbLtrFreshTableOmitsIncreaseAndDecreaseTimestamps.cs` |
| `dynamodb.ddb-ltr-get-resource-policy-on-unpolicied-table-unaffected-by-a-siblings-policy-churn` | `5861b92` | ported | `DynamoDb/DdbLtrGetResourcePolicyOnUnpoliciedTableUnaffectedByASiblingsPolicyChurn.cs` |
| `dynamodb.ddb-ltr-list-tables-cursor-lists-a-table-created-ahead-of-it-mid-walk` | `5861b92` | ported | `DynamoDb/DdbLtrListTablesCursorListsATableCreatedAheadOfItMidWalk.cs` |
| `dynamodb.ddb-ltr-list-tables-limit-over-100-rejected` | `5861b92` | ported | `DynamoDb/DdbLtrListTablesLimitOver100Rejected.cs` |
| `dynamodb.ddb-ltr-on-demand-table-reports-zero-capacity-and-on-demand-warm-throughput` | `5861b92` | ported | `DynamoDb/DdbLtrOnDemandTableReportsZeroCapacityAndOnDemandWarmThroughput.cs` |
| `dynamodb.ddb-ltr-protected-table-delete-rejected-while-its-same-named-twin-in-another-region-deletes` | `5861b92` | ported | `DynamoDb/DdbLtrProtectedTableDeleteRejectedWhileItsSameNamedTwinInAnotherRegionDeletes.cs` |
| `dynamodb.ddb-ltr-provisioned-table-omits-billing-summary-and-round-trips-capacity` | `5861b92` | ported | `DynamoDb/DdbLtrProvisionedTableOmitsBillingSummaryAndRoundTripsCapacity.cs` |
| `dynamodb.ddb-ltr-resource-policy-naming-a-nonexistent-principal-rejected` | `5861b92` | known gap: Other | `DynamoDb/DdbLtrResourcePolicyNamingANonexistentPrincipalRejected.cs` |
| `dynamodb.ddb-ltr-resource-policy-survives-update-table-with-its-revision-intact` | `5861b92` | ported | `DynamoDb/DdbLtrResourcePolicySurvivesUpdateTableWithItsRevisionIntact.cs` |
| `dynamodb.ddb-numeric-sort-key-magnitude-ceiling-rejected` | `4df2823` | ported | `DynamoDb/DdbNumericSortKeyMagnitudeCeilingRejected.cs` |
| `dynamodb.ddb-numeric-sort-key-query-orders-at-magnitude-extremes` | `4df2823` | ported | `DynamoDb/DdbNumericSortKeyQueryOrdersAtMagnitudeExtremes.cs` |
| `dynamodb.ddb-partiql-is-type-name-filters-bool-and-string-attributes` | `4df2823` | ported | `DynamoDb/DdbPartiqlIsTypeNameFiltersBoolAndStringAttributes.cs` |
| `dynamodb.ddb-partiql-is-type-name-rejects-update-leaves-item-unchanged` | `4df2823` | ported | `DynamoDb/DdbPartiqlIsTypeNameRejectsUpdateLeavesItemUnchanged.cs` |
| `dynamodb.ddb-query-filter-size-counts-binary-set-number-set-elements-and-nested-map-keys` | `abd0811` | ported | `DynamoDb/DdbQueryFilterSizeCountsBinarySetNumberSetElementsAndNestedMapKeys.cs` |
| `dynamodb.ddb-query-filter-size-counts-bytes-elements-or-keys-by-attribute-type` | `4df2823` | ported | `DynamoDb/DdbQueryFilterSizeCountsBytesElementsOrKeysByAttributeType.cs` |
| `dynamodb.ddb-query-size-function-rejected-in-key-condition` | `4df2823` | ported | `DynamoDb/DdbQuerySizeFunctionRejectedInKeyCondition.cs` |
| `dynamodb.ddb-rbp-another-regions-table-arn-rejected` | `5861b92` | ported | `DynamoDb/DdbRbpAnotherRegionsTableArnRejected.cs` |
| `dynamodb.ddb-rbp-cli-derivation-matches-the-sdk-derivation` | `5861b92` | ported | `DynamoDb/DdbRbpCliDerivationMatchesTheSdkDerivation.cs` |
| `dynamodb.ddb-rbp-create-table-attaches-its-policy-at-creation` | `5861b92` | ported | `DynamoDb/DdbRbpCreateTableAttachesItsPolicyAtCreation.cs` |
| `dynamodb.ddb-rbp-delete-conditioned-on-a-superseded-revision-rejected` | `5861b92` | ported | `DynamoDb/DdbRbpDeleteConditionedOnASupersededRevisionRejected.cs` |
| `dynamodb.ddb-rbp-delete-omitting-expected-revision-id-is-unconditional` | `5861b92` | ported | `DynamoDb/DdbRbpDeleteOmittingExpectedRevisionIdIsUnconditional.cs` |
| `dynamodb.ddb-rbp-deleted-principal-is-lazily-rewritten-to-its-unique-id-without-revoking-the-grant` | `5861b92` | ported | `DynamoDb/DdbRbpDeletedPrincipalIsLazilyRewrittenToItsUniqueIdWithoutRevokingTheGrant.cs` |
| `dynamodb.ddb-rbp-deleted-table-drops-out-of-the-policy-derivation` | `5861b92` | ported | `DynamoDb/DdbRbpDeletedTableDropsOutOfThePolicyDerivation.cs` |
| `dynamodb.ddb-rbp-derivation-spans-two-regions-and-serves-each-table-its-own-policy-document` | `5861b92` | ported | `DynamoDb/DdbRbpDerivationSpansTwoRegionsAndServesEachTableItsOwnPolicyDocument.cs` |
| `dynamodb.ddb-rbp-describe-table-omits-the-attached-policy` | `5861b92` | ported | `DynamoDb/DdbRbpDescribeTableOmitsTheAttachedPolicy.cs` |
| `dynamodb.ddb-rbp-foreign-service-action-rejected` | `5861b92` | ported | `DynamoDb/DdbRbpForeignServiceActionRejected.cs` |
| `dynamodb.ddb-rbp-identical-re-put-keeps-the-revision-and-a-change-mints-one` | `5861b92` | ported | `DynamoDb/DdbRbpIdenticalRePutKeepsTheRevisionAndAChangeMintsOne.cs` |
| `dynamodb.ddb-rbp-index-arn-as-policy-resource-rejected` | `5861b92` | ported | `DynamoDb/DdbRbpIndexArnAsPolicyResourceRejected.cs` |
| `dynamodb.ddb-rbp-malformed-policy-json-rejected` | `5861b92` | ported | `DynamoDb/DdbRbpMalformedPolicyJsonRejected.cs` |
| `dynamodb.ddb-rbp-never-created-table-arn-rejected` | `5861b92` | ported | `DynamoDb/DdbRbpNeverCreatedTableArnRejected.cs` |
| `dynamodb.ddb-rbp-no-policy-sentinel-on-a-table-with-one-rejected` | `5861b92` | ported | `DynamoDb/DdbRbpNoPolicySentinelOnATableWithOneRejected.cs` |
| `dynamodb.ddb-rbp-non-sentinel-revision-on-a-policyless-table-rejected` | `5861b92` | ported | `DynamoDb/DdbRbpNonSentinelRevisionOnAPolicylessTableRejected.cs` |
| `dynamodb.ddb-rbp-omitted-policy-version-defaults-to-2008-10-17` | `5861b92` | ported | `DynamoDb/DdbRbpOmittedPolicyVersionDefaultsTo20081017.cs` |
| `dynamodb.ddb-rbp-policy-document-round-trips-with-its-put-revision` | `5861b92` | ported | `DynamoDb/DdbRbpPolicyDocumentRoundTripsWithItsPutRevision.cs` |
| `dynamodb.ddb-rbp-policy-over-20480-bytes-rejected` | `5861b92` | ported | `DynamoDb/DdbRbpPolicyOver20480BytesRejected.cs` |
| `dynamodb.ddb-rbp-public-principal-policy-rejected` | `5861b92` | ported | `DynamoDb/DdbRbpPublicPrincipalPolicyRejected.cs` |
| `dynamodb.ddb-rbp-recreated-table-does-not-inherit-the-old-policy` | `5861b92` | ported | `DynamoDb/DdbRbpRecreatedTableDoesNotInheritTheOldPolicy.cs` |
| `dynamodb.ddb-rbp-self-lockout-policy-denied-without-confirmation` | `5861b92` | ported | `DynamoDb/DdbRbpSelfLockoutPolicyDeniedWithoutConfirmation.cs` |
| `dynamodb.ddb-rbp-stream-and-table-hold-independent-policies` | `5861b92` | ported | `DynamoDb/DdbRbpStreamAndTableHoldIndependentPolicies.cs` |
| `dynamodb.ddb-rbp-table-action-in-a-stream-policy-rejected` | `5861b92` | ported | `DynamoDb/DdbRbpTableActionInAStreamPolicyRejected.cs` |
| `dynamodb.ddb-sfa-attribute-exists-name-is-case-sensitive` | `5861b92` | ported | `DynamoDb/DdbSfaAttributeExistsNameIsCaseSensitive.cs` |
| `dynamodb.ddb-sfa-attribute-exists-on-a-value-placeholder-rejected` | `5861b92` | ported | `DynamoDb/DdbSfaAttributeExistsOnAValuePlaceholderRejected.cs` |
| `dynamodb.ddb-sfa-attribute-exists-on-the-key-attributes-matches-every-item` | `5861b92` | ported | `DynamoDb/DdbSfaAttributeExistsOnTheKeyAttributesMatchesEveryItem.cs` |
| `dynamodb.ddb-sfa-attribute-exists-scan-returns-only-items-carrying-the-attribute` | `5861b92` | ported | `DynamoDb/DdbSfaAttributeExistsScanReturnsOnlyItemsCarryingTheAttribute.cs` |
| `dynamodb.ddb-sfa-attribute-exists-with-two-operands-rejected` | `5861b92` | ported | `DynamoDb/DdbSfaAttributeExistsWithTwoOperandsRejected.cs` |
| `dynamodb.ddb-sfa-attribute-not-exists-scan-is-the-exact-complement` | `5861b92` | ported | `DynamoDb/DdbSfaAttributeNotExistsScanIsTheExactComplement.cs` |
| `dynamodb.ddb-sfa-attribute-type-splits-the-attribute-exists-set-by-type` | `5861b92` | ported | `DynamoDb/DdbSfaAttributeTypeSplitsTheAttributeExistsSetByType.cs` |
| `dynamodb.ddb-sfa-bare-reserved-sort-key-timestamp-in-key-condition-rejected` | `5861b92` | ported | `DynamoDb/DdbSfaBareReservedSortKeyTimestampInKeyConditionRejected.cs` |
| `dynamodb.ddb-sfa-cli-attribute-exists-scan-derives-the-status-tally` | `5861b92` | ported | `DynamoDb/DdbSfaCliAttributeExistsScanDerivesTheStatusTally.cs` |
| `dynamodb.ddb-sfa-condition-attribute-type-with-an-unknown-type-name-rejected` | `5861b92` | ported | `DynamoDb/DdbSfaConditionAttributeTypeWithAnUnknownTypeNameRejected.cs` |
| `dynamodb.ddb-sfa-contains-on-status-also-matches-inactive-unlike-equality` | `5861b92` | ported | `DynamoDb/DdbSfaContainsOnStatusAlsoMatchesInactiveUnlikeEquality.cs` |
| `dynamodb.ddb-sfa-empty-string-attribute-satisfies-attribute-exists` | `5861b92` | ported | `DynamoDb/DdbSfaEmptyStringAttributeSatisfiesAttributeExists.cs` |
| `dynamodb.ddb-sfa-filter-on-an-unprojected-attribute-still-narrows-the-scan` | `5861b92` | ported | `DynamoDb/DdbSfaFilterOnAnUnprojectedAttributeStillNarrowsTheScan.cs` |
| `dynamodb.ddb-sfa-legacy-not-null-with-a-value-list-rejected` | `5861b92` | ported | `DynamoDb/DdbSfaLegacyNotNullWithAValueListRejected.cs` |
| `dynamodb.ddb-sfa-legacy-scan-filter-mixed-with-filter-expression-rejected` | `5861b92` | ported | `DynamoDb/DdbSfaLegacyScanFilterMixedWithFilterExpressionRejected.cs` |
| `dynamodb.ddb-sfa-legacy-scan-filter-not-null-and-null-match-the-expression-functions` | `5861b92` | ported | `DynamoDb/DdbSfaLegacyScanFilterNotNullAndNullMatchTheExpressionFunctions.cs` |
| `dynamodb.ddb-sfa-limit-bounds-the-items-examined-before-the-attribute-filter` | `5861b92` | ported | `DynamoDb/DdbSfaLimitBoundsTheItemsExaminedBeforeTheAttributeFilter.cs` |
| `dynamodb.ddb-sfa-misspelled-attribute-exists-function-rejected` | `5861b92` | ported | `DynamoDb/DdbSfaMisspelledAttributeExistsFunctionRejected.cs` |
| `dynamodb.ddb-sfa-null-typed-attribute-satisfies-attribute-exists` | `5861b92` | ported | `DynamoDb/DdbSfaNullTypedAttributeSatisfiesAttributeExists.cs` |
| `dynamodb.ddb-sfa-ordered-comparisons-on-a-missing-attribute-are-false-unlike-not-equal` | `5861b92` | ported | `DynamoDb/DdbSfaOrderedComparisonsOnAMissingAttributeAreFalseUnlikeNotEqual.cs` |
| `dynamodb.ddb-sfa-partiql-is-missing-and-is-not-missing-split-the-sparse-attribute` | `5861b92` | ported | `DynamoDb/DdbSfaPartiqlIsMissingAndIsNotMissingSplitTheSparseAttribute.cs` |
| `dynamodb.ddb-sfa-partiql-is-not-null-counts-a-missing-attribute-as-not-null` | `5861b92` | ported | `DynamoDb/DdbSfaPartiqlIsNotNullCountsAMissingAttributeAsNotNull.cs` |
| `dynamodb.ddb-sfa-remove-on-an-absent-key-is-a-no-op-unlike-set` | `5861b92` | ported | `DynamoDb/DdbSfaRemoveOnAnAbsentKeyIsANoOpUnlikeSet.cs` |
| `dynamodb.ddb-sfa-reseeding-the-six-items-is-idempotent-under-the-filter` | `5861b92` | ported | `DynamoDb/DdbSfaReseedingTheSixItemsIsIdempotentUnderTheFilter.cs` |
| `dynamodb.ddb-sfa-seeded-table-declares-only-its-key-attributes` | `5861b92` | ported | `DynamoDb/DdbSfaSeededTableDeclaresOnlyItsKeyAttributes.cs` |
| `dynamodb.ddb-sfa-sparse-items-omit-the-attribute-on-read` | `5861b92` | ported | `DynamoDb/DdbSfaSparseItemsOmitTheAttributeOnRead.cs` |
| `dynamodb.ddb-sfa-undefined-expression-attribute-name-rejected` | `5861b92` | ported | `DynamoDb/DdbSfaUndefinedExpressionAttributeNameRejected.cs` |
| `dynamodb.ddb-sfa-unused-expression-attribute-name-in-scan-rejected` | `5861b92` | ported | `DynamoDb/DdbSfaUnusedExpressionAttributeNameInScanRejected.cs` |
| `dynamodb.ddb-ss-aliased-dotted-attribute-name-projects-the-top-level-attribute` | `5861b92` | ported | `DynamoDb/DdbSsAliasedDottedAttributeNameProjectsTheTopLevelAttribute.cs` |
| `dynamodb.ddb-ss-all-projected-attributes-on-a-base-table-scan-rejected` | `5861b92` | ported | `DynamoDb/DdbSsAllProjectedAttributesOnABaseTableScanRejected.cs` |
| `dynamodb.ddb-ss-and-binds-tighter-than-or-in-filter-expressions` | `5861b92` | ported | `DynamoDb/DdbSsAndBindsTighterThanOrInFilterExpressions.cs` |
| `dynamodb.ddb-ss-attribute-type-with-an-unknown-type-name-rejected` | `5861b92` | ported | `DynamoDb/DdbSsAttributeTypeWithAnUnknownTypeNameRejected.cs` |
| `dynamodb.ddb-ss-batch-get-item-resolves-a-respelled-numeric-sort-key` | `5861b92` | ported | `DynamoDb/DdbSsBatchGetItemResolvesARespelledNumericSortKey.cs` |
| `dynamodb.ddb-ss-batch-write-with-duplicate-keys-rejected` | `5861b92` | ported | `DynamoDb/DdbSsBatchWriteWithDuplicateKeysRejected.cs` |
| `dynamodb.ddb-ss-cli-scan-pages-merge-into-the-solve-answer` | `5861b92` | ported | `DynamoDb/DdbSsCliScanPagesMergeIntoTheSolveAnswer.cs` |
| `dynamodb.ddb-ss-consistent-scan-costs-double-and-filters-cost-nothing` | `5861b92` | ported | `DynamoDb/DdbSsConsistentScanCostsDoubleAndFiltersCostNothing.cs` |
| `dynamodb.ddb-ss-dotted-attribute-name-differs-from-the-nested-path` | `5861b92` | ported | `DynamoDb/DdbSsDottedAttributeNameDiffersFromTheNestedPath.cs` |
| `dynamodb.ddb-ss-expression-values-without-a-filter-expression-rejected` | `5861b92` | ported | `DynamoDb/DdbSsExpressionValuesWithoutAFilterExpressionRejected.cs` |
| `dynamodb.ddb-ss-filter-naming-an-undefined-expression-value-rejected` | `5861b92` | ported | `DynamoDb/DdbSsFilterNamingAnUndefinedExpressionValueRejected.cs` |
| `dynamodb.ddb-ss-filtered-scan-stops-at-the-unfiltered-scan-position` | `5861b92` | ported | `DynamoDb/DdbSsFilteredScanStopsAtTheUnfilteredScanPosition.cs` |
| `dynamodb.ddb-ss-get-item-normalises-a-numeric-sort-key` | `5861b92` | ported | `DynamoDb/DdbSsGetItemNormalisesANumericSortKey.cs` |
| `dynamodb.ddb-ss-get-item-with-a-string-typed-numeric-sort-key-rejected` | `5861b92` | ported | `DynamoDb/DdbSsGetItemWithAStringTypedNumericSortKeyRejected.cs` |
| `dynamodb.ddb-ss-in-operator-in-a-key-condition-rejected` | `5861b92` | ported | `DynamoDb/DdbSsInOperatorInAKeyConditionRejected.cs` |
| `dynamodb.ddb-ss-in-operator-with-101-operands-rejected` | `5861b92` | ported | `DynamoDb/DdbSsInOperatorWith101OperandsRejected.cs` |
| `dynamodb.ddb-ss-legacy-scan-filter-matches-filter-expression` | `5861b92` | ported | `DynamoDb/DdbSsLegacyScanFilterMatchesFilterExpression.cs` |
| `dynamodb.ddb-ss-not-binds-tighter-than-and-in-filter-expressions` | `5861b92` | ported | `DynamoDb/DdbSsNotBindsTighterThanAndInFilterExpressions.cs` |
| `dynamodb.ddb-ss-scan-filter-mixed-with-filter-expression-rejected` | `5861b92` | ported | `DynamoDb/DdbSsScanFilterMixedWithFilterExpressionRejected.cs` |
| `dynamodb.ddb-ss-score-equality-filter-matches-every-spelling-of-the-number` | `5861b92` | ported | `DynamoDb/DdbSsScoreEqualityFilterMatchesEverySpellingOfTheNumber.cs` |
| `dynamodb.ddb-ss-segment-not-below-total-segments-rejected` | `5861b92` | ported | `DynamoDb/DdbSsSegmentNotBelowTotalSegmentsRejected.cs` |
| `dynamodb.ddb-ss-select-count-scan-resumes-from-an-item-scan-page-token` | `5861b92` | ported | `DynamoDb/DdbSsSelectCountScanResumesFromAnItemScanPageToken.cs` |
| `dynamodb.ddb-ss-size-function-filters-on-string-length` | `5861b92` | ported | `DynamoDb/DdbSsSizeFunctionFiltersOnStringLength.cs` |
| `dynamodb.ddb-ss-string-filter-comparisons-order-by-bytes-with-prefix-first` | `5861b92` | ported | `DynamoDb/DdbSsStringFilterComparisonsOrderByBytesWithPrefixFirst.cs` |
| `dynamodb.ddb-ss-string-functions-are-case-sensitive` | `5861b92` | ported | `DynamoDb/DdbSsStringFunctionsAreCaseSensitive.cs` |
| `dynamodb.ddb-ss-unused-expression-attribute-name-rejected` | `5861b92` | ported | `DynamoDb/DdbSsUnusedExpressionAttributeNameRejected.cs` |
| `dynamodb.ddb-update-guarded-remove-on-a-missing-record-rejected-without-creating-it` | `5861b92` | ported | `DynamoDb/DdbUpdateGuardedRemoveOnAMissingRecordRejectedWithoutCreatingIt.cs` |
| `dynamodb.ddb-update-remove-of-partition-key-rejected-validationexception` | `5861b92` | ported | `DynamoDb/DdbUpdateRemoveOfPartitionKeyRejectedValidationexception.cs` |
| `dynamodb.ddb-wf-batch-write-item-missing-the-sort-key-rejected-whole` | `5861b92` | ported | `DynamoDb/DdbWfBatchWriteItemMissingTheSortKeyRejectedWhole.cs` |
| `dynamodb.ddb-wf-cli-scan-matches-sdk-scan-on-projection-and-count` | `5861b92` | ported | `DynamoDb/DdbWfCliScanMatchesSdkScanOnProjectionAndCount.cs` |
| `dynamodb.ddb-wf-completed-count-via-item-scan-matches-select-count` | `5861b92` | ported | `DynamoDb/DdbWfCompletedCountViaItemScanMatchesSelectCount.cs` |
| `dynamodb.ddb-wf-composite-key-table-round-trip` | `5861b92` | ported | `DynamoDb/DdbWfCompositeKeyTableRoundTrip.cs` |
| `dynamodb.ddb-wf-consistent-read-on-gsi-query-rejected` | `5861b92` | ported | `DynamoDb/DdbWfConsistentReadOnGsiQueryRejected.cs` |
| `dynamodb.ddb-wf-describe-omits-undeclared-optional-blocks` | `5861b92` | ported | `DynamoDb/DdbWfDescribeOmitsUndeclaredOptionalBlocks.cs` |
| `dynamodb.ddb-wf-filtered-scan-page-can-be-empty-while-paging-continues` | `5861b92` | ported | `DynamoDb/DdbWfFilteredScanPageCanBeEmptyWhilePagingContinues.cs` |
| `dynamodb.ddb-wf-get-item-missing-sort-key-rejected` | `5861b92` | ported | `DynamoDb/DdbWfGetItemMissingSortKeyRejected.cs` |
| `dynamodb.ddb-wf-gsi-filtered-count-query-scans-only-the-index-partition` | `5861b92` | ported | `DynamoDb/DdbWfGsiFilteredCountQueryScansOnlyTheIndexPartition.cs` |
| `dynamodb.ddb-wf-gsi-projection-all-round-trip` | `5861b92` | ported | `DynamoDb/DdbWfGsiProjectionAllRoundTrip.cs` |
| `dynamodb.ddb-wf-keys-only-gsi-query-withholds-status` | `5861b92` | ported | `DynamoDb/DdbWfKeysOnlyGsiQueryWithholdsStatus.cs` |
| `dynamodb.ddb-wf-per-workflow-gsi-queries-reproduce-the-scan-grouping` | `5861b92` | ported | `DynamoDb/DdbWfPerWorkflowGsiQueriesReproduceTheScanGrouping.cs` |
| `dynamodb.ddb-wf-pitr-recovery-period-above-35-days-rejected-leaving-the-set-period` | `5861b92` | ported | `DynamoDb/DdbWfPitrRecoveryPeriodAbove35DaysRejectedLeavingTheSetPeriod.cs` |
| `dynamodb.ddb-wf-projected-scan-returns-empty-maps-for-items-lacking-the-attribute` | `5861b92` | ported | `DynamoDb/DdbWfProjectedScanReturnsEmptyMapsForItemsLackingTheAttribute.cs` |
| `dynamodb.ddb-wf-query-without-partition-key-rejected` | `5861b92` | ported | `DynamoDb/DdbWfQueryWithoutPartitionKeyRejected.cs` |
| `dynamodb.ddb-wf-recreated-item-is-indexed-only-under-its-new-workflow` | `5861b92` | ported | `DynamoDb/DdbWfRecreatedItemIsIndexedOnlyUnderItsNewWorkflow.cs` |
| `dynamodb.ddb-wf-reset-and-reseed-converges-to-the-same-state` | `5861b92` | ported | `DynamoDb/DdbWfResetAndReseedConvergesToTheSameState.cs` |
| `dynamodb.ddb-wf-scan-projection-aliases-reserved-word-status` | `5861b92` | ported | `DynamoDb/DdbWfScanProjectionAliasesReservedWordStatus.cs` |
| `dynamodb.ddb-wf-scan-segment-without-total-segments-rejected` | `5861b92` | ported | `DynamoDb/DdbWfScanSegmentWithoutTotalSegmentsRejected.cs` |
| `dynamodb.ddb-wf-select-count-with-projection-expression-rejected` | `5861b92` | ported | `DynamoDb/DdbWfSelectCountWithProjectionExpressionRejected.cs` |
| `dynamodb.ddb-wf-sparse-gsi-never-indexes-items-without-the-index-key` | `5861b92` | ported | `DynamoDb/DdbWfSparseGsiNeverIndexesItemsWithoutTheIndexKey.cs` |
| `dynamodb.ddb-wf-table-name-differing-only-in-case-is-a-separate-table` | `5861b92` | ported | `DynamoDb/DdbWfTableNameDifferingOnlyInCaseIsASeparateTable.cs` |
| `dynamodb.ddb-wf-transact-write-items-seeds-the-same-estate-as-batch-write` | `5861b92` | ported | `DynamoDb/DdbWfTransactWriteItemsSeedsTheSameEstateAsBatchWrite.cs` |
| `dynamodb.ddb-wf-ttl-enable-accepts-key-attribute` | `5861b92` | ported | `DynamoDb/DdbWfTtlEnableAcceptsKeyAttribute.cs` |
| `dynamodb.ddb-wf-unaliased-reserved-word-projection-rejected` | `5861b92` | ported | `DynamoDb/DdbWfUnaliasedReservedWordProjectionRejected.cs` |
| `dynamodb.ddb-wf-warm-throughput-defaults-applied` | `5861b92` | known gap: EmulatorBudget | `DynamoDb/DdbWfWarmThroughputDefaultsApplied.cs` |
| `dynamodb.ddbctl-table-refuses-changes-while-creating-and-deleting` | `4df2823` | ported | `DynamoDb/DdbctlTableRefusesChangesWhileCreatingAndDeleting.cs` |
| `dynamodb.ddbglobal-legacy-2017-global-table-apis-rejected` | `4df2823` | ported | `DynamoDb/DdbglobalLegacy2017GlobalTableApisRejected.cs` |
| `dynamodb.ddbglobal-replica-delete-for-absent-replica-rejected` | `4df2823` | ported | `DynamoDb/DdbglobalReplicaDeleteForAbsentReplicaRejected.cs` |
| `dynamodb.ddbglobal-replica-updates-local-region-rejected` | `4df2823` | ported | `DynamoDb/DdbglobalReplicaUpdatesLocalRegionRejected.cs` |
| `dynamodb.ddbgsi-base-item-delete-removes-the-index-entry-while-a-sibling-survives` | `4df2823` | ported | `DynamoDb/DdbgsiBaseItemDeleteRemovesTheIndexEntryWhileASiblingSurvives.cs` |
| `dynamodb.ddbgsi-index-entries-do-not-cross-into-a-derived-second-region` | `4df2823` | ported | `DynamoDb/DdbgsiIndexEntriesDoNotCrossIntoADerivedSecondRegion.cs` |
| `dynamodb.ddbgsi-index-gains-no-entry-when-a-conditional-write-is-rejected` | `4df2823` | ported | `DynamoDb/DdbgsiIndexGainsNoEntryWhenAConditionalWriteIsRejected.cs` |
| `dynamodb.ddbgsi-projected-value-converges-in-the-index-after-an-update` | `4df2823` | ported | `DynamoDb/DdbgsiProjectedValueConvergesInTheIndexAfterAnUpdate.cs` |
| `dynamodb.ddbgsi-query-filter-on-a-non-projected-attribute-rejected-while-scan-matches-nothing` | `4df2823` | ported | `DynamoDb/DdbgsiQueryFilterOnANonProjectedAttributeRejectedWhileScanMatchesNothing.cs` |
| `dynamodb.ddbgsi-scan-consistent-read-on-an-index-rejected-while-base-scan-succeeds` | `4df2823` | ported | `DynamoDb/DdbgsiScanConsistentReadOnAnIndexRejectedWhileBaseScanSucceeds.cs` |
| `dynamodb.deep-dynamodb-1-ddbvec-condition-on-non-schema-attribute-rejected` | `4df2823` | ported | `DynamoDb/DeepDynamodb1DdbvecConditionOnNonSchemaAttributeRejected.cs` |
| `dynamodb.deep-dynamodb-1-ddbvec-consumed-capacity-reports-vector-bytes` | `4df2823` | ported | `DynamoDb/DeepDynamodb1DdbvecConsumedCapacityReportsVectorBytes.cs` |
| `dynamodb.deep-dynamodb-1-ddbvec-delete-unknown-vector-index-rejected` | `4df2823` | ported | `DynamoDb/DeepDynamodb1DdbvecDeleteUnknownVectorIndexRejected.cs` |
| `dynamodb.deep-dynamodb-1-ddbvec-distance-functions-invert-topk-selection` | `4df2823` | ported | `DynamoDb/DeepDynamodb1DdbvecDistanceFunctionsInvertTopkSelection.cs` |
| `dynamodb.deep-dynamodb-1-ddbvec-hash-schema-search-without-condition-rejected` | `4df2823` | ported | `DynamoDb/DeepDynamodb1DdbvecHashSchemaSearchWithoutConditionRejected.cs` |
| `dynamodb.deep-dynamodb-1-ddbvec-include-projection-hides-unprojected-attributes` | `4df2823` | ported | `DynamoDb/DeepDynamodb1DdbvecIncludeProjectionHidesUnprojectedAttributes.cs` |
| `dynamodb.deep-dynamodb-1-ddbvec-index-tracks-update-and-delete-item` | `4df2823` | ported | `DynamoDb/DeepDynamodb1DdbvecIndexTracksUpdateAndDeleteItem.cs` |
| `dynamodb.deep-dynamodb-1-ddbvec-inline-filter-range-comparator-rejected` | `4df2823` | known gap: DynamoDbDetail | `DynamoDb/DeepDynamodb1DdbvecInlineFilterRangeComparatorRejected.cs` |
| `dynamodb.deep-dynamodb-1-ddbvec-search-condition-filters-below-topk-with-projection` | `4df2823` | ported | `DynamoDb/DeepDynamodb1DdbvecSearchConditionFiltersBelowTopkWithProjection.cs` |
| `dynamodb.deep-dynamodb-1-ddbvec-search-vector-dimension-mismatch-rejected` | `4df2823` | ported | `DynamoDb/DeepDynamodb1DdbvecSearchVectorDimensionMismatchRejected.cs` |
| `dynamodb.deep-dynamodb-1-ddbvec-topk-above-100-rejected` | `4df2823` | ported | `DynamoDb/DeepDynamodb1DdbvecTopkAbove100Rejected.cs` |
| `dynamodb.deep-dynamodb-1-ddbvec-two-index-updates-in-one-call-rejected` | `4df2823` | ported | `DynamoDb/DeepDynamodb1DdbvecTwoIndexUpdatesInOneCallRejected.cs` |
| `dynamodb.deep-dynamodb-1-ddbvec-unknown-index-name-rejected` | `4df2823` | ported | `DynamoDb/DeepDynamodb1DdbvecUnknownIndexNameRejected.cs` |
| `dynamodb.deep-dynamodb-1-ddbvec-update-table-backfills-preexisting-items` | `4df2823` | ported | `DynamoDb/DeepDynamodb1DdbvecUpdateTableBackfillsPreexistingItems.cs` |
| `dynamodb.deep-dynamodb-2-describe-item-count-lags-scan` | `4df2823` | ported | `DynamoDb/DeepDynamodb2DescribeItemCountLagsScan.cs` |
| `dynamodb.deep-dynamodb-2-list-append-operand-order` | `4df2823` | ported | `DynamoDb/DeepDynamodb2ListAppendOperandOrder.cs` |
| `dynamodb.deep-dynamodb-2-list-index-clauses-read-one-pre-image` | `4df2823` | ported | `DynamoDb/DeepDynamodb2ListIndexClausesReadOnePreImage.cs` |
| `dynamodb.deep-dynamodb-2-list-index-on-non-list-rejected` | `4df2823` | ported | `DynamoDb/DeepDynamodb2ListIndexOnNonListRejected.cs` |
| `dynamodb.deep-dynamodb-2-overlapping-document-paths-rejected` | `4df2823` | ported | `DynamoDb/DeepDynamodb2OverlappingDocumentPathsRejected.cs` |
| `dynamodb.deep-dynamodb-2-remove-list-index-out-of-bounds-is-noop` | `4df2823` | ported | `DynamoDb/DeepDynamodb2RemoveListIndexOutOfBoundsIsNoop.cs` |
| `dynamodb.deep-dynamodb-2-remove-list-indices-resolve-against-original` | `4df2823` | ported | `DynamoDb/DeepDynamodb2RemoveListIndicesResolveAgainstOriginal.cs` |
| `dynamodb.deep-dynamodb-2-same-list-index-in-two-clauses-rejected` | `4df2823` | ported | `DynamoDb/DeepDynamodb2SameListIndexInTwoClausesRejected.cs` |
| `dynamodb.deep-dynamodb-2-set-list-index-out-of-bounds-appends` | `4df2823` | ported | `DynamoDb/DeepDynamodb2SetListIndexOutOfBoundsAppends.cs` |
| `dynamodb.deep-dynamodb-2-set-list-index-replaces-in-place` | `4df2823` | ported | `DynamoDb/DeepDynamodb2SetListIndexReplacesInPlace.cs` |
| `dynamodb.deep-dynamodb-2-set-nested-path-on-missing-parent-rejected` | `4df2823` | ported | `DynamoDb/DeepDynamodb2SetNestedPathOnMissingParentRejected.cs` |
| `dynamodb.deep-dynamodb-2-shrinking-update-charges-larger-image` | `4df2823` | ported | `DynamoDb/DeepDynamodb2ShrinkingUpdateChargesLargerImage.cs` |
| `dynamodb.deep-dynamodb-2-update-clauses-read-one-pre-image` | `4df2823` | ported | `DynamoDb/DeepDynamodb2UpdateClausesReadOnePreImage.cs` |
| `dynamodb.deep-expression-attribute-value-in-condition-and-set-rejected-before-conditional-check` | `4df2823` | ported | `DynamoDb/DeepExpressionAttributeValueInConditionAndSetRejectedBeforeConditionalCheck.cs` |
| `dynamodb.delete-backup-in-use-during-restore-rejected` | `4df2823` | ported | `DynamoDb/DeleteBackupInUseDuringRestoreRejected.cs` |
| `dynamodb.delete-backup-malformed-arn-rejected-at-every-length` | `5861b92` | ported | `DynamoDb/DeleteBackupMalformedArnRejectedAtEveryLength.cs` |
| `dynamodb.delete-backup-not-found-rejected` | `4df2823` | ported | `DynamoDb/DeleteBackupNotFoundRejected.cs` |
| `dynamodb.delete-item` | `4df2823` | ported | `DynamoDb/DeleteItem.cs` |
| `dynamodb.delete-item-condition-attribute-type-with-an-unknown-type-name-rejected` | `abd0811` | ported | `DynamoDb/DeleteItemConditionAttributeTypeWithAnUnknownTypeNameRejected.cs` |
| `dynamodb.delete-item-condition-begins-with-binary-set-operand-rejected` | `8105249` | ported | `DynamoDb/DeleteItemConditionBeginsWithBinarySetOperandRejected.cs` |
| `dynamodb.delete-item-condition-between-bounds-validated` | `4df2823` | ported | `DynamoDb/DeleteItemConditionBetweenBoundsValidated.cs` |
| `dynamodb.delete-item-condition-contains-list-of-maps-partial-operand-false` | `abd0811` | ported | `DynamoDb/DeleteItemConditionContainsListOfMapsPartialOperandFalse.cs` |
| `dynamodb.delete-item-condition-expression-attribute-not-exists` | `4df2823` | ported | `DynamoDb/DeleteItemConditionExpressionAttributeNotExists.cs` |
| `dynamodb.delete-item-condition-expression-invalid-attribute-name-rejected` | `4df2823` | ported | `DynamoDb/DeleteItemConditionExpressionInvalidAttributeNameRejected.cs` |
| `dynamodb.delete-item-condition-expression-non-distinct-operands-rejected` | `abd0811` | ported | `DynamoDb/DeleteItemConditionExpressionNonDistinctOperandsRejected.cs` |
| `dynamodb.delete-item-condition-function-pins-size-nested-absence-bs-type-and-members` | `abd0811` | ported | `DynamoDb/DeleteItemConditionFunctionPinsSizeNestedAbsenceBsTypeAndMembers.cs` |
| `dynamodb.delete-item-condition-functions-that-hold-apply-the-delete` | `abd0811` | ported | `DynamoDb/DeleteItemConditionFunctionsThatHoldApplyTheDelete.cs` |
| `dynamodb.delete-item-condition-in-operand-compares-maps-structurally` | `abd0811` | ported | `DynamoDb/DeleteItemConditionInOperandComparesMapsStructurally.cs` |
| `dynamodb.delete-item-condition-in-with-101-operands-rejected` | `f50b34c` | ported | `DynamoDb/DeleteItemConditionInWith101OperandsRejected.cs` |
| `dynamodb.delete-item-condition-list-nested-ordering-not-in-parenthesized-forms-near-miss-rejected` | `abd0811` | ported | `DynamoDb/DeleteItemConditionListNestedOrderingNotInParenthesizedFormsNearMissRejected.cs` |
| `dynamodb.delete-item-condition-nested-map-member-existence-gates-the-delete` | `abd0811` | ported | `DynamoDb/DeleteItemConditionNestedMapMemberExistenceGatesTheDelete.cs` |
| `dynamodb.delete-item-condition-or-and-precedence-applies-the-delete` | `abd0811` | ported | `DynamoDb/DeleteItemConditionOrAndPrecedenceAppliesTheDelete.cs` |
| `dynamodb.delete-item-condition-type-mismatch-and-absent-size-evaluate-false` | `abd0811` | ported | `DynamoDb/DeleteItemConditionTypeMismatchAndAbsentSizeEvaluateFalse.cs` |
| `dynamodb.delete-item-conditional-check-failure-response-carries-no-consumed-capacity` | `abd0811` | ported | `DynamoDb/DeleteItemConditionalCheckFailureResponseCarriesNoConsumedCapacity.cs` |
| `dynamodb.delete-item-expected-and-conditionexpression-mutually-exclusive-rejected` | `4df2823` | ported | `DynamoDb/DeleteItemExpectedAndConditionexpressionMutuallyExclusiveRejected.cs` |
| `dynamodb.delete-item-expected-unknown-comparison-operator-rejected` | `5861b92` | ported | `DynamoDb/DeleteItemExpectedUnknownComparisonOperatorRejected.cs` |
| `dynamodb.delete-item-expression-attribute-name-value-over-65535-rejected` | `5861b92` | ported | `DynamoDb/DeleteItemExpressionAttributeNameValueOver65535Rejected.cs` |
| `dynamodb.delete-item-idempotent-missing-key` | `4df2823` | ported | `DynamoDb/DeleteItemIdempotentMissingKey.cs` |
| `dynamodb.delete-item-key-duplicate-set-member-byte-order-rejected` | `4df2823` | ported | `DynamoDb/DeleteItemKeyDuplicateSetMemberByteOrderRejected.cs` |
| `dynamodb.delete-item-keyed-by-a-gsi-attribute-rejected-and-the-item-stays-indexed` | `763441b` | ported | `DynamoDb/DeleteItemKeyedByAGsiAttributeRejectedAndTheItemStaysIndexed.cs` |
| `dynamodb.delete-item-lowercase-conditional-operator-rejected` | `5861b92` | ported | `DynamoDb/DeleteItemLowercaseConditionalOperatorRejected.cs` |
| `dynamodb.delete-item-missing-the-sort-key-rejected-and-item-kept` | `763441b` | ported | `DynamoDb/DeleteItemMissingTheSortKeyRejectedAndItemKept.cs` |
| `dynamodb.delete-item-nonexistent-key-is-noop` | `4df2823` | ported | `DynamoDb/DeleteItemNonexistentKeyIsNoop.cs` |
| `dynamodb.delete-item-of-large-item-on-drained-one-wcu-table-rejected` | `5861b92` | known gap: DynamoDbThroughput | `DynamoDb/DeleteItemOfLargeItemOnDrainedOneWcuTableRejected.cs` |
| `dynamodb.delete-item-of-large-item-on-drained-table-rejected` | `5861b92` | known gap: DynamoDbThroughput | `DynamoDb/DeleteItemOfLargeItemOnDrainedTableRejected.cs` |
| `dynamodb.delete-item-on-a-missing-item-still-consumes-a-write-unit` | `4df2823` | ported | `DynamoDb/DeleteItemOnAMissingItemStillConsumesAWriteUnit.cs` |
| `dynamodb.delete-item-on-a-partition-a-resource-policy-denies-rejected` | `8105249` | ported | `DynamoDb/DeleteItemOnAPartitionAResourcePolicyDeniesRejected.cs` |
| `dynamodb.delete-item-on-an-item-a-transaction-writes-rejected` | `8105249` | known gap: DynamoDbTransactionConflicts | `DynamoDb/DeleteItemOnAnItemATransactionWritesRejected.cs` |
| `dynamodb.delete-item-racing-write-transaction-never-leaves-a-torn-pair` | `8105249` | ported | `DynamoDb/DeleteItemRacingWriteTransactionNeverLeavesATornPair.cs` |
| `dynamodb.delete-item-return-values-on-condition-check-failure-all-new-rejected` | `5861b92` | ported | `DynamoDb/DeleteItemReturnValuesOnConditionCheckFailureAllNewRejected.cs` |
| `dynamodb.delete-item-three-term-condition-expression-and-gates-the-delete` | `abd0811` | ported | `DynamoDb/DeleteItemThreeTermConditionExpressionAndGatesTheDelete.cs` |
| `dynamodb.delete-item-write-capacity-billed-on-deleted-item-size` | `4df2823` | ported | `DynamoDb/DeleteItemWriteCapacityBilledOnDeletedItemSize.cs` |
| `dynamodb.delete-item-write-capacity-billed-on-mixed-number-binary-set-item-size` | `abd0811` | ported | `DynamoDb/DeleteItemWriteCapacityBilledOnMixedNumberBinarySetItemSize.cs` |
| `dynamodb.delete-of-absent-key-and-remove-of-absent-attribute-stream-no-record` | `8105249` | ported | `DynamoDb/DeleteOfAbsentKeyAndRemoveOfAbsentAttributeStreamNoRecord.cs` |
| `dynamodb.delete-resource-policy-idempotent` | `4df2823` | ported | `DynamoDb/DeleteResourcePolicyIdempotent.cs` |
| `dynamodb.delete-resource-policy-nonexistent-idempotent-or-rejected` | `4df2823` | ported | `DynamoDb/DeleteResourcePolicyNonexistentIdempotentOrRejected.cs` |
| `dynamodb.delete-resource-policy-right-after-put-refused-until-the-hold-lapses` | `763441b` | ported | `DynamoDb/DeleteResourcePolicyRightAfterPutRefusedUntilTheHoldLapses.cs` |
| `dynamodb.delete-resource-policy-right-after-put-rejected` | `763441b` | ported | `DynamoDb/DeleteResourcePolicyRightAfterPutRejected.cs` |
| `dynamodb.delete-set-operand-type-mismatch-rejected` | `4df2823` | ported | `DynamoDb/DeleteSetOperandTypeMismatchRejected.cs` |
| `dynamodb.delete-table-arn-over-1024-chars-rejected` | `5861b92` | ported | `DynamoDb/DeleteTableArnOver1024CharsRejected.cs` |
| `dynamodb.delete-table-case-variant-name-not-found-and-table-survives` | `763441b` | ported | `DynamoDb/DeleteTableCaseVariantNameNotFoundAndTableSurvives.cs` |
| `dynamodb.delete-table-source-region-within-24h-of-replica-add-rejected` | `4df2823` | ported | `DynamoDb/DeleteTableSourceRegionWithin24hOfReplicaAddRejected.cs` |
| `dynamodb.delete-table-takes-its-global-secondary-index-with-it` | `763441b` | ported | `DynamoDb/DeleteTableTakesItsGlobalSecondaryIndexWithIt.cs` |
| `dynamodb.delete-table-twice-rejected-not-silently-succeeds` | `4df2823` | ported | `DynamoDb/DeleteTableTwiceRejectedNotSilentlySucceeds.cs` |
| `dynamodb.delete-table-with-active-gsi-reports-deleting` | `4df2823` | ported | `DynamoDb/DeleteTableWithActiveGsiReportsDeleting.cs` |
| `dynamodb.delete-table-with-pending-policy-update-rejected` | `763441b` | ported | `DynamoDb/DeleteTableWithPendingPolicyUpdateRejected.cs` |
| `dynamodb.deleted-table-refuses-item-calls-and-its-name-returns-empty` | `763441b` | known gap: EmulatorBudget | `DynamoDb/DeletedTableRefusesItemCallsAndItsNameReturnsEmpty.cs` |
| `dynamodb.deletetable-tablename-wrong-json-type-serialization-exception` | `abd0811` | ported | `DynamoDb/DeletetableTablenameWrongJsonTypeSerializationException.cs` |
| `dynamodb.deletion-protection-blocks-delete` | `4df2823` | ported | `DynamoDb/DeletionProtectionBlocksDelete.cs` |
| `dynamodb.deletion-protection-permits-item-deletes-and-survives-a-stream-update` | `4df2823` | ported | `DynamoDb/DeletionProtectionPermitsItemDeletesAndSurvivesAStreamUpdate.cs` |
| `dynamodb.deletion-protection-turned-on-by-update-table-refuses-delete` | `4df2823` | ported | `DynamoDb/DeletionProtectionTurnedOnByUpdateTableRefusesDelete.cs` |
| `dynamodb.deploy-cfn-gsi-queryable-after-deploy` | `4df2823` | not ported | CloudFormation stacks |
| `dynamodb.deploy-cfn-stream-arn-captures-writes` | `4df2823` | not ported | CloudFormation stacks |
| `dynamodb.deploy-cfn-table-duplicate-name-create-rejected` | `4df2823` | not ported | CloudFormation stacks |
| `dynamodb.deploy-cfn-table-put-get-roundtrip` | `4df2823` | not ported | CloudFormation stacks |
| `dynamodb.deploy-cfn-ttl-attribute-expires-item` | `4df2823` | not ported | CloudFormation stacks |
| `dynamodb.deploy-dynamodb-1-cfn-global-table-bidirectional-then-replica-removal-rejected` | `4df2823` | not ported | CloudFormation stacks |
| `dynamodb.describe-backup-not-found-rejected` | `4df2823` | ported | `DynamoDb/DescribeBackupNotFoundRejected.cs` |
| `dynamodb.describe-bulk-operation-progress-never-regresses-and-ends-at-the-input-size` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.describe-continuous-backups-deleted-table-rejected` | `abd0811` | ported | `DynamoDb/DescribeContinuousBackupsDeletedTableRejected.cs` |
| `dynamodb.describe-contributor-insights-index-name-length-bounds-rejected` | `5861b92` | ported | `DynamoDb/DescribeContributorInsightsIndexNameLengthBoundsRejected.cs` |
| `dynamodb.describe-contributor-insights-index-name-pattern-rejected` | `5861b92` | ported | `DynamoDb/DescribeContributorInsightsIndexNamePatternRejected.cs` |
| `dynamodb.describe-contributor-insights-index-under-table-grant-rejected` | `763441b` | ported | `DynamoDb/DescribeContributorInsightsIndexUnderTableGrantRejected.cs` |
| `dynamodb.describe-contributor-insights-not-found-rejected` | `4df2823` | ported | `DynamoDb/DescribeContributorInsightsNotFoundRejected.cs` |
| `dynamodb.describe-contributor-insights-resource-not-found-rejected` | `4df2823` | ported | `DynamoDb/DescribeContributorInsightsResourceNotFoundRejected.cs` |
| `dynamodb.describe-endpoints` | `4df2823` | ported | `DynamoDb/DescribeEndpoints.cs` |
| `dynamodb.describe-endpoints-raw-answer-names-an-address-that-serves-own-table` | `5861b92` | ported | `DynamoDb/DescribeEndpointsRawAnswerNamesAnAddressThatServesOwnTable.cs` |
| `dynamodb.describe-endpoints-returns-server-endpoints` | `4df2823` | ported | `DynamoDb/DescribeEndpointsReturnsServerEndpoints.cs` |
| `dynamodb.describe-global-table-not-found-rejected` | `4df2823` | ported | `DynamoDb/DescribeGlobalTableNotFoundRejected.cs` |
| `dynamodb.describe-import-arn-outside-length-bounds-rejected-as-invalid` | `5861b92` | ported | `DynamoDb/DescribeImportArnOutsideLengthBoundsRejectedAsInvalid.cs` |
| `dynamodb.describe-import-not-found-rejected` | `4df2823` | not ported | S3 (exports and imports) |
| `dynamodb.describe-kinesis-streaming-destination-resource-not-found-rejected` | `4df2823` | ported | `DynamoDb/DescribeKinesisStreamingDestinationResourceNotFoundRejected.cs` |
| `dynamodb.describe-limits` | `4df2823` | ported | `DynamoDb/DescribeLimits.cs` |
| `dynamodb.describe-limits-returns-account-capacity` | `4df2823` | ported | `DynamoDb/DescribeLimitsReturnsAccountCapacity.cs` |
| `dynamodb.describe-table-after-create-table-converges-to-the-created-table` | `8105249` | ported | `DynamoDb/DescribeTableAfterCreateTableConvergesToTheCreatedTable.cs` |
| `dynamodb.describe-table-after-delete-table-reads-deleting-until-not-found` | `abd0811` | ported | `DynamoDb/DescribeTableAfterDeleteTableReadsDeletingUntilNotFound.cs` |
| `dynamodb.describe-table-lists-every-gsi-and-queries-honour-its-projection` | `763441b` | ported | `DynamoDb/DescribeTableListsEveryGsiAndQueriesHonourItsProjection.cs` |
| `dynamodb.describe-table-not-found-before-create-and-after-delete-active-schema-between` | `763441b` | ported | `DynamoDb/DescribeTableNotFoundBeforeCreateAndAfterDeleteActiveSchemaBetween.cs` |
| `dynamodb.describe-table-reports-each-gsi-and-its-query-returns-that-projection` | `763441b` | ported | `DynamoDb/DescribeTableReportsEachGsiAndItsQueryReturnsThatProjection.cs` |
| `dynamodb.describe-table-returns-each-member-create-table-set` | `abd0811` | ported | `DynamoDb/DescribeTableReturnsEachMemberCreateTableSet.cs` |
| `dynamodb.describetable-authorization-header-and-x-amz-algorithm-query-conflict-rejected` | `4df2823` | ported | `DynamoDb/DescribetableAuthorizationHeaderAndXAmzAlgorithmQueryConflictRejected.cs` |
| `dynamodb.describetable-tablename-wrong-json-type-rejected` | `abd0811` | ported | `DynamoDb/DescribetableTablenameWrongJsonTypeRejected.cs` |
| `dynamodb.disable-kinesis-destination-on-deleted-table-rejected` | `763441b` | not ported | Kinesis streaming destinations |
| `dynamodb.disable-kinesis-never-enabled` | `4df2823` | not ported | Kinesis streaming destinations |
| `dynamodb.disable-kinesis-streaming-destination-not-enabled-rejected` | `4df2823` | not ported | Kinesis streaming destinations |
| `dynamodb.disable-kinesis-streaming-destination-omits-configuration` | `4df2823` | not ported | Kinesis streaming destinations |
| `dynamodb.disabling-a-stream-that-does-not-exist-rejected` | `4df2823` | ported | `DynamoDb/DisablingAStreamThatDoesNotExistRejected.cs` |
| `dynamodb.discovered-endpoint-rejects-conditional-put-like-the-regional-endpoint` | `5861b92` | ported | `DynamoDb/DiscoveredEndpointRejectsConditionalPutLikeTheRegionalEndpoint.cs` |
| `dynamodb.discovery-enabled-and-disabled-clients-share-items-and-refusals-on-own-table` | `f50b34c` | ported | `DynamoDb/DiscoveryEnabledAndDisabledClientsShareItemsAndRefusalsOnOwnTable.cs` |
| `dynamodb.document-nesting-depth-32-levels-accepted-33-rejected` | `4df2823` | ported | `DynamoDb/DocumentNestingDepth32LevelsAccepted33Rejected.cs` |
| `dynamodb.duplicate-set-members-in-condition-key-and-transact-rejected` | `4df2823` | ported | `DynamoDb/DuplicateSetMembersInConditionKeyAndTransactRejected.cs` |
| `dynamodb.e2e-ddb-frc-query-filtered-records-count-lifecycle` | `5861b92` | not ported | CloudFormation stacks |
| `dynamodb.e2e-ddb-gsi-scan-and-fetch-record-lifecycle` | `5861b92` | not ported | CloudFormation stacks |
| `dynamodb.e2e-ddb-rbp-resource-policy-tables-lifecycle` | `5861b92` | not ported | CloudFormation stacks |
| `dynamodb.e2e-ddb-sfa-scan-filter-by-attribute-lifecycle` | `5861b92` | not ported | CloudFormation stacks |
| `dynamodb.e2e-ddb-ss-scan-dynamodb-table-by-status-lifecycle` | `5861b92` | not ported | CloudFormation stacks |
| `dynamodb.e2e-ddb-wf-query-workflow-status-analysis-lifecycle` | `5861b92` | not ported | CloudFormation stacks |
| `dynamodb.e2e-event-sourcing` | `4df2823` | ported | `DynamoDb/E2eEventSourcing.cs` |
| `dynamodb.e2e-optimistic-locking` | `4df2823` | ported | `DynamoDb/E2eOptimisticLocking.cs` |
| `dynamodb.e2e-order-fulfillment-concurrent-stock-contention` | `4df2823` | ported | `DynamoDb/E2eOrderFulfillmentConcurrentStockContention.cs` |
| `dynamodb.e2e-order-fulfillment-conditional-workflow` | `4df2823` | ported | `DynamoDb/E2eOrderFulfillmentConditionalWorkflow.cs` |
| `dynamodb.e2e-paginated-export` | `4df2823` | ported | `DynamoDb/E2ePaginatedExport.cs` |
| `dynamodb.e2e-resource-policy-grant-revoke-access-flow` | `4df2823` | ported | `DynamoDb/E2eResourcePolicyGrantRevokeAccessFlow.cs` |
| `dynamodb.e2e-shopping-cart-workflow` | `4df2823` | ported | `DynamoDb/E2eShoppingCartWorkflow.cs` |
| `dynamodb.empty-and-duplicate-set-members-rejected-for-ss-ns-and-bs` | `4df2823` | ported | `DynamoDb/EmptyAndDuplicateSetMembersRejectedForSsNsAndBs.cs` |
| `dynamodb.empty-string-and-binary-base-table-keys-rejected` | `4df2823` | ported | `DynamoDb/EmptyStringAndBinaryBaseTableKeysRejected.cs` |
| `dynamodb.empty-string-expression-rejected-across-operations` | `4df2823` | ported | `DynamoDb/EmptyStringExpressionRejectedAcrossOperations.cs` |
| `dynamodb.empty-value-filter-expression-and-legacy-scan-filter-selection` | `4df2823` | ported | `DynamoDb/EmptyValueFilterExpressionAndLegacyScanFilterSelection.cs` |
| `dynamodb.enable-kinesis-invalid-arn` | `4df2823` | not ported | Kinesis streaming destinations |
| `dynamodb.enable-kinesis-streaming-destination-already-active-rejected` | `4df2823` | not ported | Kinesis streaming destinations |
| `dynamodb.enabling-a-stream-that-already-exists-rejected` | `4df2823` | ported | `DynamoDb/EnablingAStreamThatAlreadyExistsRejected.cs` |
| `dynamodb.enclosing-operation-allow-admits-transactions-only-plain-put-rejected` | `763441b` | ported | `DynamoDb/EnclosingOperationAllowAdmitsTransactionsOnlyPlainPutRejected.cs` |
| `dynamodb.enclosing-operation-deny-blocks-transact-put-but-not-plain-put-rejected` | `763441b` | ported | `DynamoDb/EnclosingOperationDenyBlocksTransactPutButNotPlainPutRejected.cs` |
| `dynamodb.error-conditional-check-failed-shape` | `4df2823` | ported | `DynamoDb/ErrorConditionalCheckFailedShape.cs` |
| `dynamodb.error-query-without-key-condition` | `4df2823` | ported | `DynamoDb/ErrorQueryWithoutKeyCondition.cs` |
| `dynamodb.error-resource-not-found` | `4df2823` | ported | `DynamoDb/ErrorResourceNotFound.cs` |
| `dynamodb.error-table-already-exists` | `4df2823` | ported | `DynamoDb/ErrorTableAlreadyExists.cs` |
| `dynamodb.error-validation-empty-key` | `4df2823` | ported | `DynamoDb/ErrorValidationEmptyKey.cs` |
| `dynamodb.eventually-consistent-get-consumes-half-of-a-strong-get` | `4df2823` | ported | `DynamoDb/EventuallyConsistentGetConsumesHalfOfAStrongGet.cs` |
| `dynamodb.exclusive-start-key-outside-range-and-missing-attribute-rejected` | `4df2823` | ported | `DynamoDb/ExclusiveStartKeyOutsideRangeAndMissingAttributeRejected.cs` |
| `dynamodb.execute-statement-attribute-exists-two-operands-rejected` | `abd0811` | ported | `DynamoDb/ExecuteStatementAttributeExistsTwoOperandsRejected.cs` |
| `dynamodb.execute-statement-conditional-update-failure` | `4df2823` | ported | `DynamoDb/ExecuteStatementConditionalUpdateFailure.cs` |
| `dynamodb.execute-statement-extra-token-after-complete-statement-rejected` | `4df2823` | ported | `DynamoDb/ExecuteStatementExtraTokenAfterCompleteStatementRejected.cs` |
| `dynamodb.execute-statement-function-requires-document-path-or-operand-count-rejected` | `4df2823` | ported | `DynamoDb/ExecuteStatementFunctionRequiresDocumentPathOrOperandCountRejected.cs` |
| `dynamodb.execute-statement-gsi-consistent-read-rejected-while-lsi-consistent-read-succeeds` | `4df2823` | ported | `DynamoDb/ExecuteStatementGsiConsistentReadRejectedWhileLsiConsistentReadSucceeds.cs` |
| `dynamodb.execute-statement-in-operator-with-101-operands-rejected` | `abd0811` | ported | `DynamoDb/ExecuteStatementInOperatorWith101OperandsRejected.cs` |
| `dynamodb.execute-statement-index-select-paginated-token-rejected-on-other-index` | `4df2823` | ported | `DynamoDb/ExecuteStatementIndexSelectPaginatedTokenRejectedOnOtherIndex.cs` |
| `dynamodb.execute-statement-index-select-past-gsi-read-capacity-names-index-rejected` | `f50b34c` | known gap: DynamoDbThroughput | `DynamoDb/ExecuteStatementIndexSelectPastGsiReadCapacityNamesIndexRejected.cs` |
| `dynamodb.execute-statement-insert-parameter-nesting-depth-32-levels-accepted-33-rejected` | `abd0811` | ported | `DynamoDb/ExecuteStatementInsertParameterNestingDepth32LevelsAccepted33Rejected.cs` |
| `dynamodb.execute-statement-invalid-partiql-rejected` | `4df2823` | ported | `DynamoDb/ExecuteStatementInvalidPartiqlRejected.cs` |
| `dynamodb.execute-statement-is-not-missing-holds-for-a-false-boolean` | `8105249` | ported | `DynamoDb/ExecuteStatementIsNotMissingHoldsForAFalseBoolean.cs` |
| `dynamodb.execute-statement-limit-clause-rejected` | `4df2823` | ported | `DynamoDb/ExecuteStatementLimitClauseRejected.cs` |
| `dynamodb.execute-statement-literal-leading-dot-with-no-mantissa-digit-rejected` | `4df2823` | ported | `DynamoDb/ExecuteStatementLiteralLeadingDotWithNoMantissaDigitRejected.cs` |
| `dynamodb.execute-statement-malformed-literal-rejected` | `4df2823` | ported | `DynamoDb/ExecuteStatementMalformedLiteralRejected.cs` |
| `dynamodb.execute-statement-missing-clause-rejected` | `4df2823` | ported | `DynamoDb/ExecuteStatementMissingClauseRejected.cs` |
| `dynamodb.execute-statement-missing-literal-comparison-operators-rejected` | `4df2823` | ported | `DynamoDb/ExecuteStatementMissingLiteralComparisonOperatorsRejected.cs` |
| `dynamodb.execute-statement-next-token-over-32768-rejected` | `5861b92` | ported | `DynamoDb/ExecuteStatementNextTokenOver32768Rejected.cs` |
| `dynamodb.execute-statement-next-token-resent-with-other-parameters-rejected` | `8105249` | ported | `DynamoDb/ExecuteStatementNextTokenResentWithOtherParametersRejected.cs` |
| `dynamodb.execute-statement-number-literal-exponent-and-leading-dot-forms` | `4df2823` | ported | `DynamoDb/ExecuteStatementNumberLiteralExponentAndLeadingDotForms.cs` |
| `dynamodb.execute-statement-number-precision-in-update-set-and-key-equality` | `4df2823` | ported | `DynamoDb/ExecuteStatementNumberPrecisionInUpdateSetAndKeyEquality.cs` |
| `dynamodb.execute-statement-ordering-comparison-rejects-parameterized-boolean-operand` | `4df2823` | ported | `DynamoDb/ExecuteStatementOrderingComparisonRejectsParameterizedBooleanOperand.cs` |
| `dynamodb.execute-statement-parameter-count-and-key-type-mismatch-rejected` | `4df2823` | ported | `DynamoDb/ExecuteStatementParameterCountAndKeyTypeMismatchRejected.cs` |
| `dynamodb.execute-statement-parameter-map-key-length-bounds-rejected` | `5861b92` | ported | `DynamoDb/ExecuteStatementParameterMapKeyLengthBoundsRejected.cs` |
| `dynamodb.execute-statement-quoting-rules` | `4df2823` | ported | `DynamoDb/ExecuteStatementQuotingRules.cs` |
| `dynamodb.execute-statement-rejects-foreign-next-token` | `4df2823` | ported | `DynamoDb/ExecuteStatementRejectsForeignNextToken.cs` |
| `dynamodb.execute-statement-rejects-non-numeric-n-parameter` | `4df2823` | ported | `DynamoDb/ExecuteStatementRejectsNonNumericNParameter.cs` |
| `dynamodb.execute-statement-rejects-out-of-range-n-parameter` | `4df2823` | ported | `DynamoDb/ExecuteStatementRejectsOutOfRangeNParameter.cs` |
| `dynamodb.execute-statement-return-consumed-capacity-enum-rejected` | `abd0811` | ported | `DynamoDb/ExecuteStatementReturnConsumedCapacityEnumRejected.cs` |
| `dynamodb.execute-statement-select-multi-attribute-gsi-key-rejected` | `4df2823` | ported | `DynamoDb/ExecuteStatementSelectMultiAttributeGsiKeyRejected.cs` |
| `dynamodb.execute-statement-select-past-one-rcu-names-table-read-reason-rejected` | `f50b34c` | known gap: DynamoDbThroughput | `DynamoDb/ExecuteStatementSelectPastOneRcuNamesTableReadReasonRejected.cs` |
| `dynamodb.execute-statement-select-through-gsi-without-equality-scans-and-filters` | `4df2823` | ported | `DynamoDb/ExecuteStatementSelectThroughGsiWithoutEqualityScansAndFilters.cs` |
| `dynamodb.execute-statement-undefined-function-and-projection-function-rejected` | `4df2823` | ported | `DynamoDb/ExecuteStatementUndefinedFunctionAndProjectionFunctionRejected.cs` |
| `dynamodb.execute-statement-update-condition-failure-returns-old-item-rejected` | `4df2823` | ported | `DynamoDb/ExecuteStatementUpdateConditionFailureReturnsOldItemRejected.cs` |
| `dynamodb.execute-statement-update-missing-sort-key-rejected` | `4df2823` | ported | `DynamoDb/ExecuteStatementUpdateMissingSortKeyRejected.cs` |
| `dynamodb.execute-statement-vector-index-qualified-select-rejected` | `4df2823` | ported | `DynamoDb/ExecuteStatementVectorIndexQualifiedSelectRejected.cs` |
| `dynamodb.execute-transaction-attribute-type-mismatch-on-number-set-cancels-both-rejected` | `8105249` | ported | `DynamoDb/ExecuteTransactionAttributeTypeMismatchOnNumberSetCancelsBothRejected.cs` |
| `dynamodb.execute-transaction-client-token-idempotent-mismatch-rejected` | `4df2823` | ported | `DynamoDb/ExecuteTransactionClientTokenIdempotentMismatchRejected.cs` |
| `dynamodb.execute-transaction-condition-failure-cancels-and-bills-nothing` | `4df2823` | ported | `DynamoDb/ExecuteTransactionConditionFailureCancelsAndBillsNothing.cs` |
| `dynamodb.execute-transaction-duplicate-insert-rolls-back-sibling-insert` | `4df2823` | ported | `DynamoDb/ExecuteTransactionDuplicateInsertRollsBackSiblingInsert.cs` |
| `dynamodb.execute-transaction-empty-parameters-list-rejected` | `5861b92` | ported | `DynamoDb/ExecuteTransactionEmptyParametersListRejected.cs` |
| `dynamodb.execute-transaction-empty-statement-list-rejected` | `5861b92` | ported | `DynamoDb/ExecuteTransactionEmptyStatementListRejected.cs` |
| `dynamodb.execute-transaction-exceeds-100-statements-rejected` | `4df2823` | ported | `DynamoDb/ExecuteTransactionExceeds100StatementsRejected.cs` |
| `dynamodb.execute-transaction-exists-condition-statement-commits-or-cancels` | `4df2823` | ported | `DynamoDb/ExecuteTransactionExistsConditionStatementCommitsOrCancels.cs` |
| `dynamodb.execute-transaction-exists-contains-on-string-set-gates-the-sibling-update` | `8105249` | ported | `DynamoDb/ExecuteTransactionExistsContainsOnStringSetGatesTheSiblingUpdate.cs` |
| `dynamodb.execute-transaction-idempotency` | `4df2823` | ported | `DynamoDb/ExecuteTransactionIdempotency.cs` |
| `dynamodb.execute-transaction-index-select-top-level-validation-not-cancellation` | `4df2823` | ported | `DynamoDb/ExecuteTransactionIndexSelectTopLevelValidationNotCancellation.cs` |
| `dynamodb.execute-transaction-losing-to-a-concurrent-transaction-writes-none-of-its-statements` | `f50b34c` | known gap: DynamoDbTransactionConflicts | `DynamoDb/ExecuteTransactionLosingToAConcurrentTransactionWritesNoneOfItsStatements.cs` |
| `dynamodb.execute-transaction-malformed-statement-rejects-whole-call` | `4df2823` | ported | `DynamoDb/ExecuteTransactionMalformedStatementRejectsWholeCall.cs` |
| `dynamodb.execute-transaction-mixed-read-and-write-statements-rejected` | `4df2823` | ported | `DynamoDb/ExecuteTransactionMixedReadAndWriteStatementsRejected.cs` |
| `dynamodb.execute-transaction-multi-table-partiql-atomicity` | `4df2823` | ported | `DynamoDb/ExecuteTransactionMultiTablePartiqlAtomicity.cs` |
| `dynamodb.execute-transaction-on-large-item-throttled-at-one-wcu-rejected` | `5861b92` | known gap: DynamoDbThroughput | `DynamoDb/ExecuteTransactionOnLargeItemThrottledAtOneWcuRejected.cs` |
| `dynamodb.execute-transaction-parameter-map-key-over-65535-chars-rejected` | `5861b92` | ported | `DynamoDb/ExecuteTransactionParameterMapKeyOver65535CharsRejected.cs` |
| `dynamodb.execute-transaction-read-response-shapes-and-write-consumed-capacity` | `4df2823` | ported | `DynamoDb/ExecuteTransactionReadResponseShapesAndWriteConsumedCapacity.cs` |
| `dynamodb.execute-transaction-read-responses-three-way-shape-and-write-consumed-capacity` | `4df2823` | ported | `DynamoDb/ExecuteTransactionReadResponsesThreeWayShapeAndWriteConsumedCapacity.cs` |
| `dynamodb.execute-transaction-replay-bills-exactly-wcu-then-rcu` | `4df2823` | ported | `DynamoDb/ExecuteTransactionReplayBillsExactlyWcuThenRcu.cs` |
| `dynamodb.execute-transaction-return-values-on-condition-failure-all-new-rejected` | `5861b92` | ported | `DynamoDb/ExecuteTransactionReturnValuesOnConditionFailureAllNewRejected.cs` |
| `dynamodb.execute-transaction-select-past-one-rcu-throttled-rejected` | `f50b34c` | known gap: DynamoDbThroughput | `DynamoDb/ExecuteTransactionSelectPastOneRcuThrottledRejected.cs` |
| `dynamodb.execute-transaction-set-add-commits` | `4df2823` | ported | `DynamoDb/ExecuteTransactionSetAddCommits.cs` |
| `dynamodb.execute-transaction-shared-token-concurrent-submitters-apply-once` | `5861b92` | ported | `DynamoDb/ExecuteTransactionSharedTokenConcurrentSubmittersApplyOnce.cs` |
| `dynamodb.execute-transaction-update-path-invalid-for-stored-item-cancels-rejected` | `abd0811` | ported | `DynamoDb/ExecuteTransactionUpdatePathInvalidForStoredItemCancelsRejected.cs` |
| `dynamodb.execute-transaction-write-naming-absent-table-cancels-sibling-insert-rejected` | `f50b34c` | ported | `DynamoDb/ExecuteTransactionWriteNamingAbsentTableCancelsSiblingInsertRejected.cs` |
| `dynamodb.execute-transaction-writes-maintain-gsi-and-lsi-entries` | `abd0811` | ported | `DynamoDb/ExecuteTransactionWritesMaintainGsiAndLsiEntries.cs` |
| `dynamodb.export-client-token-conflict` | `4df2823` | not ported | S3 (exports and imports) |
| `dynamodb.export-conflict-duplicate-rejected` | `4df2823` | not ported | S3 (exports and imports) |
| `dynamodb.export-invalid-export-time-rejected` | `4df2823` | not ported | S3 (exports and imports) |
| `dynamodb.export-invalid-time` | `4df2823` | not ported | S3 (exports and imports) |
| `dynamodb.export-lifecycle` | `4df2823` | not ported | S3 (exports and imports) |
| `dynamodb.export-table-lifecycle-to-completed` | `4df2823` | not ported | S3 (exports and imports) |
| `dynamodb.export-table-to-point-in-time-invalid-export-format-rejected` | `abd0811` | not ported | S3 (exports and imports) |
| `dynamodb.export-to-point-in-time-invalid-time-rejected` | `4df2823` | not ported | S3 (exports and imports) |
| `dynamodb.expression-attribute-keys-without-prefix-rejected-on-item-ops` | `4df2823` | ported | `DynamoDb/ExpressionAttributeKeysWithoutPrefixRejectedOnItemOps.cs` |
| `dynamodb.expression-attribute-map-key-syntax-and-length-rejected` | `4df2823` | ported | `DynamoDb/ExpressionAttributeMapKeySyntaxAndLengthRejected.cs` |
| `dynamodb.expression-attribute-names` | `4df2823` | ported | `DynamoDb/ExpressionAttributeNames.cs` |
| `dynamodb.expression-attribute-placeholders-without-an-expression-rejected` | `4df2823` | ported | `DynamoDb/ExpressionAttributePlaceholdersWithoutAnExpressionRejected.cs` |
| `dynamodb.filter-and-key-condition-expression-size-limit-rejected` | `4df2823` | ported | `DynamoDb/FilterAndKeyConditionExpressionSizeLimitRejected.cs` |
| `dynamodb.filter-expression-operator-limit-in-counts-as-one` | `4df2823` | ported | `DynamoDb/FilterExpressionOperatorLimitInCountsAsOne.cs` |
| `dynamodb.get-item-and-query-expression-and-legacy-parameter-mixing-rejected` | `abd0811` | ported | `DynamoDb/GetItemAndQueryExpressionAndLegacyParameterMixingRejected.cs` |
| `dynamodb.get-item-and-query-return-consumed-capacity-invalid-enum-rejected` | `4df2823` | ported | `DynamoDb/GetItemAndQueryReturnConsumedCapacityInvalidEnumRejected.cs` |
| `dynamodb.get-item-attributes-to-get-omits-a-missing-attribute` | `4df2823` | ported | `DynamoDb/GetItemAttributesToGetOmitsAMissingAttribute.cs` |
| `dynamodb.get-item-by-a-global-index-key-instead-of-the-table-key-rejected` | `763441b` | ported | `DynamoDb/GetItemByAGlobalIndexKeyInsteadOfTheTableKeyRejected.cs` |
| `dynamodb.get-item-key-with-attribute-outside-schema-rejected` | `4df2823` | ported | `DynamoDb/GetItemKeyWithAttributeOutsideSchemaRejected.cs` |
| `dynamodb.get-item-keyed-by-a-gsi-attribute-rejected-while-the-index-finds-the-item` | `763441b` | ported | `DynamoDb/GetItemKeyedByAGsiAttributeRejectedWhileTheIndexFindsTheItem.cs` |
| `dynamodb.get-item-missing-range-key-rejected` | `4df2823` | ported | `DynamoDb/GetItemMissingRangeKeyRejected.cs` |
| `dynamodb.get-item-past-read-capacity-names-table-read-reason-rejected` | `5861b92` | known gap: DynamoDbThroughput | `DynamoDb/GetItemPastReadCapacityNamesTableReadReasonRejected.cs` |
| `dynamodb.get-item-projection-expression-alias-substitution-exceeds-4kb-accepted` | `4df2823` | ported | `DynamoDb/GetItemProjectionExpressionAliasSubstitutionExceeds4kbAccepted.cs` |
| `dynamodb.get-item-projection-name-substitute-length-bound-rejected` | `8105249` | ported | `DynamoDb/GetItemProjectionNameSubstituteLengthBoundRejected.cs` |
| `dynamodb.get-item-projection-through-set-index-or-scalar-member-selects-nothing` | `f50b34c` | ported | `DynamoDb/GetItemProjectionThroughSetIndexOrScalarMemberSelectsNothing.cs` |
| `dynamodb.get-item-query-unaliased-dotted-name-is-a-nested-path` | `4df2823` | ported | `DynamoDb/GetItemQueryUnaliasedDottedNameIsANestedPath.cs` |
| `dynamodb.get-item-unaliased-reserved-word-in-a-projection-path-segment-rejected` | `4df2823` | ported | `DynamoDb/GetItemUnaliasedReservedWordInAProjectionPathSegmentRejected.cs` |
| `dynamodb.get-item-with-only-the-partition-key-of-a-composite-key-rejected` | `763441b` | ported | `DynamoDb/GetItemWithOnlyThePartitionKeyOfACompositeKeyRejected.cs` |
| `dynamodb.get-nonexistent-item-returns-empty` | `4df2823` | ported | `DynamoDb/GetNonexistentItemReturnsEmpty.cs` |
| `dynamodb.get-resource-policy-malformed-arn-rejected` | `4df2823` | ported | `DynamoDb/GetResourcePolicyMalformedArnRejected.cs` |
| `dynamodb.get-resource-policy-not-found-rejected` | `4df2823` | ported | `DynamoDb/GetResourcePolicyNotFoundRejected.cs` |
| `dynamodb.global-table-already-exists` | `4df2823` | ported | `DynamoDb/GlobalTableAlreadyExists.cs` |
| `dynamodb.global-table-create-describe-update-list` | `4df2823` | ported | `DynamoDb/GlobalTableCreateDescribeUpdateList.cs` |
| `dynamodb.global-table-lifecycle` | `4df2823` | ported | `DynamoDb/GlobalTableLifecycle.cs` |
| `dynamodb.global-table-lifecycle-create-describe-update` | `4df2823` | ported | `DynamoDb/GlobalTableLifecycleCreateDescribeUpdate.cs` |
| `dynamodb.global-table-mrsc-strong-consistency-and-conditional-write-conflict` | `4df2823` | ported | `DynamoDb/GlobalTableMrscStrongConsistencyAndConditionalWriteConflict.cs` |
| `dynamodb.global-table-mrsc-unsupported-configuration-rejected` | `4df2823` | ported | `DynamoDb/GlobalTableMrscUnsupportedConfigurationRejected.cs` |
| `dynamodb.global-table-not-found` | `4df2823` | ported | `DynamoDb/GlobalTableNotFound.cs` |
| `dynamodb.global-table-replica-already-exists-rejected` | `4df2823` | ported | `DynamoDb/GlobalTableReplicaAlreadyExistsRejected.cs` |
| `dynamodb.global-table-replica-item-replication-round-trip` | `4df2823` | ported | `DynamoDb/GlobalTableReplicaItemReplicationRoundTrip.cs` |
| `dynamodb.global-table-settings-describe-update` | `4df2823` | not ported | Application Auto Scaling |
| `dynamodb.global-table-settings-describe-update-roundtrip` | `4df2823` | not ported | Application Auto Scaling |
| `dynamodb.global-table-settings-index-not-found` | `4df2823` | ported | `DynamoDb/GlobalTableSettingsIndexNotFound.cs` |
| `dynamodb.global-table-settings-update` | `4df2823` | ported | `DynamoDb/GlobalTableSettingsUpdate.cs` |
| `dynamodb.gsi-add-and-remove-online` | `4df2823` | ported | `DynamoDb/GsiAddAndRemoveOnline.cs` |
| `dynamodb.gsi-added-online-indexes-items-written-while-it-builds` | `4df2823` | ported | `DynamoDb/GsiAddedOnlineIndexesItemsWrittenWhileItBuilds.cs` |
| `dynamodb.gsi-added-to-a-populated-table-backfills-every-preexisting-item` | `4df2823` | ported | `DynamoDb/GsiAddedToAPopulatedTableBackfillsEveryPreexistingItem.cs` |
| `dynamodb.gsi-added-to-a-populated-table-excludes-a-type-mismatched-item` | `4df2823` | ported | `DynamoDb/GsiAddedToAPopulatedTableExcludesATypeMismatchedItem.cs` |
| `dynamodb.gsi-consistent-read-rejected-while-lsi-consistent-read-succeeds` | `4df2823` | ported | `DynamoDb/GsiConsistentReadRejectedWhileLsiConsistentReadSucceeds.cs` |
| `dynamodb.gsi-creating-blocks-delete-table` | `4df2823` | ported | `DynamoDb/GsiCreatingBlocksDeleteTable.cs` |
| `dynamodb.gsi-creating-blocks-other-index-but-accepts-self-delete` | `4df2823` | ported | `DynamoDb/GsiCreatingBlocksOtherIndexButAcceptsSelfDelete.cs` |
| `dynamodb.gsi-delete-prunes-unshared-attribute-definitions-while-lsi-survives` | `4df2823` | ported | `DynamoDb/GsiDeletePrunesUnsharedAttributeDefinitionsWhileLsiSurvives.cs` |
| `dynamodb.gsi-duplicate-composite-keys-do-not-collapse` | `4df2823` | ported | `DynamoDb/GsiDuplicateCompositeKeysDoNotCollapse.cs` |
| `dynamodb.gsi-filtered-scan-examines-every-index-entry-and-bills-like-the-unfiltered-scan` | `763441b` | ported | `DynamoDb/GsiFilteredScanExaminesEveryIndexEntryAndBillsLikeTheUnfilteredScan.cs` |
| `dynamodb.gsi-filtered-scan-reads-only-index-entries-and-discards-misses` | `763441b` | ported | `DynamoDb/GsiFilteredScanReadsOnlyIndexEntriesAndDiscardsMisses.cs` |
| `dynamodb.gsi-four-hash-attribute-key-query-order-free-and-tracks-moves-and-deletes` | `4df2823` | ported | `DynamoDb/GsiFourHashAttributeKeyQueryOrderFreeAndTracksMovesAndDeletes.cs` |
| `dynamodb.gsi-hash-only-query-orders-by-two-range-keys-sparse-range-item-excluded` | `abd0811` | ported | `DynamoDb/GsiHashOnlyQueryOrdersByTwoRangeKeysSparseRangeItemExcluded.cs` |
| `dynamodb.gsi-independent-throughput-scaling` | `4df2823` | ported | `DynamoDb/GsiIndependentThroughputScaling.cs` |
| `dynamodb.gsi-key-attribute-must-be-scalar` | `4df2823` | ported | `DynamoDb/GsiKeyAttributeMustBeScalar.cs` |
| `dynamodb.gsi-key-attribute-update-moves-the-index-entry` | `4df2823` | ported | `DynamoDb/GsiKeyAttributeUpdateMovesTheIndexEntry.cs` |
| `dynamodb.gsi-multi-attribute-hash-key-query-without-every-attribute-rejected` | `4df2823` | ported | `DynamoDb/GsiMultiAttributeHashKeyQueryWithoutEveryAttributeRejected.cs` |
| `dynamodb.gsi-multi-attribute-sort-key-orders-number-then-binary-components` | `763441b` | ported | `DynamoDb/GsiMultiAttributeSortKeyOrdersNumberThenBinaryComponents.cs` |
| `dynamodb.gsi-projection-include` | `4df2823` | ported | `DynamoDb/GsiProjectionInclude.cs` |
| `dynamodb.gsi-projection-keys-only` | `4df2823` | ported | `DynamoDb/GsiProjectionKeysOnly.cs` |
| `dynamodb.gsi-query` | `4df2823` | ported | `DynamoDb/GsiQuery.cs` |
| `dynamodb.gsi-query-attributes-to-get-validation` | `4df2823` | ported | `DynamoDb/GsiQueryAttributesToGetValidation.cs` |
| `dynamodb.gsi-query-consistent-read-rejected` | `4df2823` | ported | `DynamoDb/GsiQueryConsistentReadRejected.cs` |
| `dynamodb.gsi-query-consumes-half-a-read-unit` | `4df2823` | ported | `DynamoDb/GsiQueryConsumesHalfAReadUnit.cs` |
| `dynamodb.gsi-query-exclusive-start-key-missing-an-index-key-attribute-rejected` | `4df2823` | ported | `DynamoDb/GsiQueryExclusiveStartKeyMissingAnIndexKeyAttributeRejected.cs` |
| `dynamodb.gsi-query-filter-on-base-table-pk-and-sk-narrows-to-one-item` | `abd0811` | ported | `DynamoDb/GsiQueryFilterOnBaseTablePkAndSkNarrowsToOneItem.cs` |
| `dynamodb.gsi-query-filter-on-its-own-aliased-key-attribute-rejected` | `abd0811` | ported | `DynamoDb/GsiQueryFilterOnItsOwnAliasedKeyAttributeRejected.cs` |
| `dynamodb.gsi-query-filter-on-its-own-key-attributes-rejected` | `abd0811` | ported | `DynamoDb/GsiQueryFilterOnItsOwnKeyAttributesRejected.cs` |
| `dynamodb.gsi-query-last-evaluated-key-carries-every-table-and-index-key-attribute` | `4df2823` | ported | `DynamoDb/GsiQueryLastEvaluatedKeyCarriesEveryTableAndIndexKeyAttribute.cs` |
| `dynamodb.gsi-query-omits-attributes-the-projection-excludes` | `4df2823` | ported | `DynamoDb/GsiQueryOmitsAttributesTheProjectionExcludes.cs` |
| `dynamodb.gsi-query-paginates-with-last-evaluated-key` | `4df2823` | ported | `DynamoDb/GsiQueryPaginatesWithLastEvaluatedKey.cs` |
| `dynamodb.gsi-query-paging-over-tied-index-keys-matches-unpaged-read` | `4df2823` | ported | `DynamoDb/GsiQueryPagingOverTiedIndexKeysMatchesUnpagedRead.cs` |
| `dynamodb.gsi-query-select-all-attributes-exclusive-start-key-missing-or-extra-attribute-rejected` | `abd0811` | ported | `DynamoDb/GsiQuerySelectAllAttributesExclusiveStartKeyMissingOrExtraAttributeRejected.cs` |
| `dynamodb.gsi-read-capacity-is-sized-by-the-projection-not-the-base-item` | `4df2823` | ported | `DynamoDb/GsiReadCapacityIsSizedByTheProjectionNotTheBaseItem.cs` |
| `dynamodb.gsi-scan-all-projection-and-filtered-limit-paging` | `4df2823` | ported | `DynamoDb/GsiScanAllProjectionAndFilteredLimitPaging.cs` |
| `dynamodb.gsi-scan-filter-expression-parenthesized-or-under-and` | `4df2823` | ported | `DynamoDb/GsiScanFilterExpressionParenthesizedOrUnderAnd.cs` |
| `dynamodb.gsi-scan-pagination-over-tied-index-sort-key` | `4df2823` | ported | `DynamoDb/GsiScanPaginationOverTiedIndexSortKey.cs` |
| `dynamodb.gsi-scan-unused-filter-expression-value-rejected` | `4df2823` | ported | `DynamoDb/GsiScanUnusedFilterExpressionValueRejected.cs` |
| `dynamodb.gsi-still-creating-refuses-query-and-scan` | `5861b92` | ported | `DynamoDb/GsiStillCreatingRefusesQueryAndScan.cs` |
| `dynamodb.gsi-write-capacity-update-below-one-rejected` | `5861b92` | ported | `DynamoDb/GsiWriteCapacityUpdateBelowOneRejected.cs` |
| `dynamodb.gzip-accepted-query-answer-crc32-covers-the-compressed-bytes` | `8105249` | ported | `DynamoDb/GzipAcceptedQueryAnswerCrc32CoversTheCompressedBytes.cs` |
| `dynamodb.hot-partition-key-throttled-while-distributed-keys-at-same-rate-rejected` | `4df2823` | known gap: DynamoDbThroughput | `DynamoDb/HotPartitionKeyThrottledWhileDistributedKeysAtSameRateRejected.cs` |
| `dynamodb.import-client-token-reused-with-other-parameters-rejected` | `5861b92` | not ported | S3 (exports and imports) |
| `dynamodb.import-gsi-index-name-outside-charset-rejected` | `5861b92` | not ported | S3 (exports and imports) |
| `dynamodb.import-gzip-dynamodb-json-keeps-every-attribute-type` | `5861b92` | not ported | S3 (exports and imports) |
| `dynamodb.import-key-prefix-admits-only-objects-under-it` | `5861b92` | not ported | S3 (exports and imports) |
| `dynamodb.import-not-found` | `4df2823` | not ported | S3 (exports and imports) |
| `dynamodb.import-table-conflict-rejected` | `4df2823` | not ported | S3 (exports and imports) |
| `dynamodb.import-table-describe-list-workflow` | `4df2823` | not ported | S3 (exports and imports) |
| `dynamodb.import-table-gsi-write-capacity-below-one-rejected` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.import-table-lifecycle` | `4df2823` | not ported | S3 (exports and imports) |
| `dynamodb.import-table-lifecycle-to-completed` | `4df2823` | not ported | S3 (exports and imports) |
| `dynamodb.import-table-malformed-item-reports-exact-failure` | `4df2823` | not ported | S3 (exports and imports) |
| `dynamodb.import-table-on-demand-with-provisioned-throughput-rejected` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.import-table-provisioned-without-throughput-rejected` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.import-table-provisioned-write-capacity-below-one-rejected` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.import-table-read-capacity-below-one-rejected` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.import-target-in-use` | `4df2823` | not ported | S3 (exports and imports) |
| `dynamodb.import-with-gsi-serves-imported-items-through-the-index` | `5861b92` | not ported | S3 (exports and imports) |
| `dynamodb.include-projection-governs-index-reads-on-lsi-and-gsi` | `4df2823` | ported | `DynamoDb/IncludeProjectionGovernsIndexReadsOnLsiAndGsi.cs` |
| `dynamodb.incomplete-sigv4-signature-lists-missing-components` | `4df2823` | known gap: DynamoDbAuthentication | `DynamoDb/IncompleteSigv4SignatureListsMissingComponents.cs` |
| `dynamodb.index-projection-attribute-budget-counts-a-name-once-per-index` | `4df2823` | ported | `DynamoDb/IndexProjectionAttributeBudgetCountsANameOncePerIndex.cs` |
| `dynamodb.item-collection-metrics-reported-only-for-lsi-tables` | `4df2823` | ported | `DynamoDb/ItemCollectionMetricsReportedOnlyForLsiTables.cs` |
| `dynamodb.item-collection-metrics-scoped-to-lsi-tables-and-requests` | `4df2823` | ported | `DynamoDb/ItemCollectionMetricsScopedToLsiTablesAndRequests.cs` |
| `dynamodb.item-size-400kb-limit` | `4df2823` | ported | `DynamoDb/ItemSize400kbLimit.cs` |
| `dynamodb.item-size-boundary-across-multiple-long-attribute-names` | `4df2823` | ported | `DynamoDb/ItemSizeBoundaryAcrossMultipleLongAttributeNames.cs` |
| `dynamodb.item-size-limit-counts-list-element-overhead` | `4df2823` | ported | `DynamoDb/ItemSizeLimitCountsListElementOverhead.cs` |
| `dynamodb.item-size-limit-enforced-at-400kb` | `4df2823` | ported | `DynamoDb/ItemSizeLimitEnforcedAt400kb.cs` |
| `dynamodb.item-size-limit-is-aggregate-not-per-attribute-rejected` | `4df2823` | ported | `DynamoDb/ItemSizeLimitIsAggregateNotPerAttributeRejected.cs` |
| `dynamodb.key-condition-illegal-sort-key-operator-rejected` | `4df2823` | ported | `DynamoDb/KeyConditionIllegalSortKeyOperatorRejected.cs` |
| `dynamodb.key-size-limits-on-batch-get-delete-update-and-binary-keys` | `4df2823` | ported | `DynamoDb/KeySizeLimitsOnBatchGetDeleteUpdateAndBinaryKeys.cs` |
| `dynamodb.keys-only-and-all-projections-are-exempt-from-the-attribute-budget` | `4df2823` | ported | `DynamoDb/KeysOnlyAndAllProjectionsAreExemptFromTheAttributeBudget.cs` |
| `dynamodb.keys-only-gsi-query-and-scan-page-by-projected-entry-size-not-base-item-size` | `4df2823` | ported | `DynamoDb/KeysOnlyGsiQueryAndScanPageByProjectedEntrySizeNotBaseItemSize.cs` |
| `dynamodb.keys-only-gsi-string-sort-key-pages-in-byte-order` | `4df2823` | ported | `DynamoDb/KeysOnlyGsiStringSortKeyPagesInByteOrder.cs` |
| `dynamodb.kinesis-destination-not-found` | `4df2823` | ported | `DynamoDb/KinesisDestinationNotFound.cs` |
| `dynamodb.kinesis-streaming-destination-enable-disable-lifecycle` | `4df2823` | not ported | Kinesis streaming destinations |
| `dynamodb.kinesis-streaming-destination-lifecycle` | `4df2823` | not ported | Kinesis streaming destinations |
| `dynamodb.kinesis-streaming-lifecycle` | `4df2823` | not ported | Kinesis streaming destinations |
| `dynamodb.legacy-attribute-updates-add-binary-scalar-rejected` | `abd0811` | ported | `DynamoDb/LegacyAttributeUpdatesAddBinaryScalarRejected.cs` |
| `dynamodb.legacy-attribute-updates-add-list-onto-stored-boolean-rejected` | `f50b34c` | ported | `DynamoDb/LegacyAttributeUpdatesAddListOntoStoredBooleanRejected.cs` |
| `dynamodb.legacy-attribute-updates-add-onto-stored-null-rejected` | `f50b34c` | ported | `DynamoDb/LegacyAttributeUpdatesAddOntoStoredNullRejected.cs` |
| `dynamodb.legacy-attribute-updates-add-scalar-or-set-onto-stored-list-rejected` | `f50b34c` | ported | `DynamoDb/LegacyAttributeUpdatesAddScalarOrSetOntoStoredListRejected.cs` |
| `dynamodb.legacy-attribute-updates-combined-delete-add-set-add-list-on-absent-item` | `abd0811` | ported | `DynamoDb/LegacyAttributeUpdatesCombinedDeleteAddSetAddListOnAbsentItem.cs` |
| `dynamodb.legacy-attribute-updates-delete-index-key-and-set-members-return-values` | `abd0811` | ported | `DynamoDb/LegacyAttributeUpdatesDeleteIndexKeyAndSetMembersReturnValues.cs` |
| `dynamodb.legacy-attribute-updates-dotted-name-is-literal` | `4df2823` | ported | `DynamoDb/LegacyAttributeUpdatesDottedNameIsLiteral.cs` |
| `dynamodb.legacy-attribute-updates-dotted-name-writes-top-level-attribute-beside-boolean` | `f50b34c` | ported | `DynamoDb/LegacyAttributeUpdatesDottedNameWritesTopLevelAttributeBesideBoolean.cs` |
| `dynamodb.legacy-attribute-updates-expected-mismatch-returns-stored-item-rejected` | `5861b92` | ported | `DynamoDb/LegacyAttributeUpdatesExpectedMismatchReturnsStoredItemRejected.cs` |
| `dynamodb.legacy-attribute-updates-put-whole-map-and-mixed-delete-put-return-values` | `abd0811` | ported | `DynamoDb/LegacyAttributeUpdatesPutWholeMapAndMixedDeletePutReturnValues.cs` |
| `dynamodb.legacy-attributes-to-get-duplicate-name-rejected` | `4df2823` | ported | `DynamoDb/LegacyAttributesToGetDuplicateNameRejected.cs` |
| `dynamodb.legacy-attributes-to-get-empty-item-and-whole-nested-values` | `4df2823` | ported | `DynamoDb/LegacyAttributesToGetEmptyItemAndWholeNestedValues.cs` |
| `dynamodb.legacy-delete-item-expected-on-absent-attribute-returns-stored-item-rejected` | `5861b92` | ported | `DynamoDb/LegacyDeleteItemExpectedOnAbsentAttributeReturnsStoredItemRejected.cs` |
| `dynamodb.legacy-expected-and-default-or-explicit-put-item-ge-exists-false` | `4df2823` | ported | `DynamoDb/LegacyExpectedAndDefaultOrExplicitPutItemGeExistsFalse.cs` |
| `dynamodb.legacy-expected-and-default-or-explicit-update-delete-ge-exists-false` | `4df2823` | ported | `DynamoDb/LegacyExpectedAndDefaultOrExplicitUpdateDeleteGeExistsFalse.cs` |
| `dynamodb.legacy-expected-comparator-type-mismatch-on-put` | `4df2823` | ported | `DynamoDb/LegacyExpectedComparatorTypeMismatchOnPut.cs` |
| `dynamodb.legacy-expected-contains-in-null-comparator-matrix` | `4df2823` | ported | `DynamoDb/LegacyExpectedContainsInNullComparatorMatrix.cs` |
| `dynamodb.legacy-expected-exists-value-comparator-matrix` | `4df2823` | ported | `DynamoDb/LegacyExpectedExistsValueComparatorMatrix.cs` |
| `dynamodb.legacy-expected-list-map-value-equality` | `4df2823` | ported | `DynamoDb/LegacyExpectedListMapValueEquality.cs` |
| `dynamodb.legacy-expected-scalar-comparator-matrix-delete-item` | `4df2823` | ported | `DynamoDb/LegacyExpectedScalarComparatorMatrixDeleteItem.cs` |
| `dynamodb.legacy-expected-scalar-comparator-matrix-put-item` | `4df2823` | ported | `DynamoDb/LegacyExpectedScalarComparatorMatrixPutItem.cs` |
| `dynamodb.legacy-expected-scalar-comparator-matrix-update-item` | `4df2823` | ported | `DynamoDb/LegacyExpectedScalarComparatorMatrixUpdateItem.cs` |
| `dynamodb.legacy-keyconditions-disallowed-sort-key-operator-rejected` | `4df2823` | ported | `DynamoDb/LegacyKeyconditionsDisallowedSortKeyOperatorRejected.cs` |
| `dynamodb.legacy-keyconditions-sort-key-operators-select-and-order-items` | `4df2823` | ported | `DynamoDb/LegacyKeyconditionsSortKeyOperatorsSelectAndOrderItems.cs` |
| `dynamodb.legacy-put-item-comparison-on-absent-attribute-returns-stored-item-rejected` | `5861b92` | ported | `DynamoDb/LegacyPutItemComparisonOnAbsentAttributeReturnsStoredItemRejected.cs` |
| `dynamodb.legacy-queryfilter-list-map-value-equality` | `4df2823` | ported | `DynamoDb/LegacyQueryfilterListMapValueEquality.cs` |
| `dynamodb.legacy-queryfilter-scanfilter-keyconditions-argument-rules` | `4df2823` | ported | `DynamoDb/LegacyQueryfilterScanfilterKeyconditionsArgumentRules.cs` |
| `dynamodb.legacy-scan-query-filter-comparator-type-mismatch` | `4df2823` | ported | `DynamoDb/LegacyScanQueryFilterComparatorTypeMismatch.cs` |
| `dynamodb.list-append-operand-order-prepends-or-appends` | `4df2823` | ported | `DynamoDb/ListAppendOperandOrderPrependsOrAppends.cs` |
| `dynamodb.list-append-wrong-case-function-name-rejected` | `4df2823` | ported | `DynamoDb/ListAppendWrongCaseFunctionNameRejected.cs` |
| `dynamodb.list-backups-exclusive-start-arn-under-37-chars-rejected` | `5861b92` | ported | `DynamoDb/ListBackupsExclusiveStartArnUnder37CharsRejected.cs` |
| `dynamodb.list-backups-limit-outside-1-to-100-rejected` | `5861b92` | ported | `DynamoDb/ListBackupsLimitOutside1To100Rejected.cs` |
| `dynamodb.list-backups-lowercase-backup-type-rejected` | `5861b92` | ported | `DynamoDb/ListBackupsLowercaseBackupTypeRejected.cs` |
| `dynamodb.list-backups-reflects-lifecycle` | `4df2823` | ported | `DynamoDb/ListBackupsReflectsLifecycle.cs` |
| `dynamodb.list-contributor-insights-max-results-above-hundred-rejected` | `5861b92` | ported | `DynamoDb/ListContributorInsightsMaxResultsAboveHundredRejected.cs` |
| `dynamodb.list-contributor-insights-needs-wildcard-resource-table-scoped-policy-rejected` | `763441b` | ported | `DynamoDb/ListContributorInsightsNeedsWildcardResourceTableScopedPolicyRejected.cs` |
| `dynamodb.list-contributor-insights-pages-table-and-index` | `763441b` | ported | `DynamoDb/ListContributorInsightsPagesTableAndIndex.cs` |
| `dynamodb.list-contributor-insights-table-scoped-grant-rejected` | `763441b` | ported | `DynamoDb/ListContributorInsightsTableScopedGrantRejected.cs` |
| `dynamodb.list-exports-pagination-consistent-order` | `4df2823` | not ported | S3 (exports and imports) |
| `dynamodb.list-global-tables-reflects-created-tables` | `4df2823` | ported | `DynamoDb/ListGlobalTablesReflectsCreatedTables.cs` |
| `dynamodb.list-imports-and-exports-empty-for-new-table` | `4df2823` | ported | `DynamoDb/ListImportsAndExportsEmptyForNewTable.cs` |
| `dynamodb.list-imports-pagination-consistent-order` | `4df2823` | not ported | S3 (exports and imports) |
| `dynamodb.list-index-past-end-set-appends-and-remove-shifts` | `4df2823` | ported | `DynamoDb/ListIndexPastEndSetAppendsAndRemoveShifts.cs` |
| `dynamodb.list-tables-exclusive-start-name-length-bounds-rejected` | `5861b92` | ported | `DynamoDb/ListTablesExclusiveStartNameLengthBoundsRejected.cs` |
| `dynamodb.list-tables-exclusive-start-name-outside-pattern-rejected` | `5861b92` | ported | `DynamoDb/ListTablesExclusiveStartNameOutsidePatternRejected.cs` |
| `dynamodb.list-tables-limit-two-walk-matches-the-default-page-walk` | `abd0811` | ported | `DynamoDb/ListTablesLimitTwoWalkMatchesTheDefaultPageWalk.cs` |
| `dynamodb.list-tables-pages-names-in-byte-order-across-punctuation` | `4df2823` | ported | `DynamoDb/ListTablesPagesNamesInByteOrderAcrossPunctuation.cs` |
| `dynamodb.list-tags-of-resource-arn-length-bounds-rejected` | `5861b92` | ported | `DynamoDb/ListTagsOfResourceArnLengthBoundsRejected.cs` |
| `dynamodb.list-tags-of-resource-arn-wrong-json-type-rejected` | `abd0811` | ported | `DynamoDb/ListTagsOfResourceArnWrongJsonTypeRejected.cs` |
| `dynamodb.lsi-consistent-query-pages-with-filter-counts-per-page` | `4df2823` | ported | `DynamoDb/LsiConsistentQueryPagesWithFilterCountsPerPage.cs` |
| `dynamodb.lsi-consistent-read` | `4df2823` | ported | `DynamoDb/LsiConsistentRead.cs` |
| `dynamodb.lsi-keys-only-projection-omits-attributes` | `4df2823` | ported | `DynamoDb/LsiKeysOnlyProjectionOmitsAttributes.cs` |
| `dynamodb.lsi-non-projected-query-charges-base-item-on-top-of-the-keys-only-index-read` | `4df2823` | ported | `DynamoDb/LsiNonProjectedQueryChargesBaseItemOnTopOfTheKeysOnlyIndexRead.cs` |
| `dynamodb.lsi-projection-include-echoes-non-key-attributes` | `4df2823` | ported | `DynamoDb/LsiProjectionIncludeEchoesNonKeyAttributes.cs` |
| `dynamodb.lsi-query` | `4df2823` | ported | `DynamoDb/LsiQuery.cs` |
| `dynamodb.lsi-query-pagination-exclusive-start-key` | `4df2823` | ported | `DynamoDb/LsiQueryPaginationExclusiveStartKey.cs` |
| `dynamodb.lsi-query-pagination-over-tied-index-sort-key` | `4df2823` | ported | `DynamoDb/LsiQueryPaginationOverTiedIndexSortKey.cs` |
| `dynamodb.lsi-query-sort-key-comparison-and-prefix-operators` | `4df2823` | ported | `DynamoDb/LsiQuerySortKeyComparisonAndPrefixOperators.cs` |
| `dynamodb.lsi-query-sort-key-comparisons-return-full-item-body` | `abd0811` | ported | `DynamoDb/LsiQuerySortKeyComparisonsReturnFullItemBody.cs` |
| `dynamodb.lsi-query-sort-key-operand-type-mismatch-rejected` | `4df2823` | ported | `DynamoDb/LsiQuerySortKeyOperandTypeMismatchRejected.cs` |
| `dynamodb.lsi-query-sort-key-value-type-mismatch-rejected` | `4df2823` | ported | `DynamoDb/LsiQuerySortKeyValueTypeMismatchRejected.cs` |
| `dynamodb.lsi-query-supports-consistent-read` | `4df2823` | ported | `DynamoDb/LsiQuerySupportsConsistentRead.cs` |
| `dynamodb.lsi-scan-all-and-include-projections-with-consistent-read` | `4df2823` | ported | `DynamoDb/LsiScanAllAndIncludeProjectionsWithConsistentRead.cs` |
| `dynamodb.lsi-scan-exclusive-start-key-missing-an-index-key-attribute-rejected` | `abd0811` | ported | `DynamoDb/LsiScanExclusiveStartKeyMissingAnIndexKeyAttributeRejected.cs` |
| `dynamodb.lsi-scan-filter-and-limit-paging-over-tied-sort-key` | `abd0811` | ported | `DynamoDb/LsiScanFilterAndLimitPagingOverTiedSortKey.cs` |
| `dynamodb.lsi-scan-pagination-exclusive-start-key` | `4df2823` | ported | `DynamoDb/LsiScanPaginationExclusiveStartKey.cs` |
| `dynamodb.lsi-scan-pagination-over-tied-index-sort-key` | `4df2823` | ported | `DynamoDb/LsiScanPaginationOverTiedIndexSortKey.cs` |
| `dynamodb.lsi-select-all-attributes-query-bills-base-table-per-item-across-multiple-items` | `abd0811` | ported | `DynamoDb/LsiSelectAllAttributesQueryBillsBaseTablePerItemAcrossMultipleItems.cs` |
| `dynamodb.lsi-sparse-item-omitted-from-index-query-and-scan` | `4df2823` | ported | `DynamoDb/LsiSparseItemOmittedFromIndexQueryAndScan.cs` |
| `dynamodb.malformed-n-in-expression-value-rejected-before-evaluation` | `4df2823` | ported | `DynamoDb/MalformedNInExpressionValueRejectedBeforeEvaluation.cs` |
| `dynamodb.malformed-n-in-key-is-top-level-validation-not-cancellation` | `4df2823` | ported | `DynamoDb/MalformedNInKeyIsTopLevelValidationNotCancellation.cs` |
| `dynamodb.mid-flight-socket-kill-recovery-probe-proves-exactly-once` | `4df2823` | ported | `DynamoDb/MidFlightSocketKillRecoveryProbeProvesExactlyOnce.cs` |
| `dynamodb.multi-attribute-gsi-empty-string-key-component-rejected` | `8105249` | ported | `DynamoDb/MultiAttributeGsiEmptyStringKeyComponentRejected.cs` |
| `dynamodb.multi-attribute-gsi-membership-follows-updates-to-one-key-attribute` | `8105249` | ported | `DynamoDb/MultiAttributeGsiMembershipFollowsUpdatesToOneKeyAttribute.cs` |
| `dynamodb.multiple-simultaneous-constraint-violations-rejected` | `4df2823` | ported | `DynamoDb/MultipleSimultaneousConstraintViolationsRejected.cs` |
| `dynamodb.nested-placeholder-path-missing-segment-rejected` | `abd0811` | ported | `DynamoDb/NestedPlaceholderPathMissingSegmentRejected.cs` |
| `dynamodb.nesting-depth-error-precedence-across-malformed-requests` | `4df2823` | ported | `DynamoDb/NestingDepthErrorPrecedenceAcrossMalformedRequests.cs` |
| `dynamodb.nesting-depth-limit-applies-to-attribute-updates-and-condition-only-values` | `4df2823` | ported | `DynamoDb/NestingDepthLimitAppliesToAttributeUpdatesAndConditionOnlyValues.cs` |
| `dynamodb.nesting-depth-limit-covers-transact-condition-check-and-legacy-expected-values` | `4df2823` | ported | `DynamoDb/NestingDepthLimitCoversTransactConditionCheckAndLegacyExpectedValues.cs` |
| `dynamodb.nesting-depth-limit-enforced-at-32-levels` | `4df2823` | ported | `DynamoDb/NestingDepthLimitEnforcedAt32Levels.cs` |
| `dynamodb.new-index-on-a-provisioned-table-requires-its-own-throughput` | `4df2823` | ported | `DynamoDb/NewIndexOnAProvisionedTableRequiresItsOwnThroughput.cs` |
| `dynamodb.null-false-batchget-mixed-projection-and-query-keyconditions-with-expressions` | `4df2823` | ported | `DynamoDb/NullFalseBatchgetMixedProjectionAndQueryKeyconditionsWithExpressions.cs` |
| `dynamodb.number-byte-cost-exact-at-400kb-boundary-put-item-and-batch-write-item` | `4df2823` | ported | `DynamoDb/NumberByteCostExactAt400kbBoundaryPutItemAndBatchWriteItem.cs` |
| `dynamodb.number-byte-cost-matches-documented-approximation` | `4df2823` | ported | `DynamoDb/NumberByteCostMatchesDocumentedApproximation.cs` |
| `dynamodb.number-byte-cost-trailing-zero-trim-depends-on-fraction-presence` | `abd0811` | ported | `DynamoDb/NumberByteCostTrailingZeroTrimDependsOnFractionPresence.cs` |
| `dynamodb.number-byte-cost-zero-trim-and-mid-fraction-literals-at-409600-boundary` | `abd0811` | ported | `DynamoDb/NumberByteCostZeroTrimAndMidFractionLiteralsAt409600Boundary.cs` |
| `dynamodb.number-canonicalization-boundaries` | `4df2823` | ported | `DynamoDb/NumberCanonicalizationBoundaries.cs` |
| `dynamodb.number-magnitude-floor-put-update-batchwrite` | `4df2823` | ported | `DynamoDb/NumberMagnitudeFloorPutUpdateBatchwrite.cs` |
| `dynamodb.number-precision-limited-to-38-digits` | `4df2823` | ported | `DynamoDb/NumberPrecisionLimitedTo38Digits.cs` |
| `dynamodb.number-precision-overflow-in-exponent-form-rejected` | `4df2823` | ported | `DynamoDb/NumberPrecisionOverflowInExponentFormRejected.cs` |
| `dynamodb.number-set-add-type-mismatch-rejected` | `4df2823` | ported | `DynamoDb/NumberSetAddTypeMismatchRejected.cs` |
| `dynamodb.numeric-key-is-canonicalized-on-every-path` | `4df2823` | ported | `DynamoDb/NumericKeyIsCanonicalizedOnEveryPath.cs` |
| `dynamodb.numeric-sort-key-orders-numerically` | `4df2823` | ported | `DynamoDb/NumericSortKeyOrdersNumerically.cs` |
| `dynamodb.on-demand-read-ceiling-throttles-consistent-gets-rejected` | `8105249` | known gap: DynamoDbThroughput | `DynamoDb/OnDemandReadCeilingThrottlesConsistentGetsRejected.cs` |
| `dynamodb.on-demand-table-accepts-a-new-index-with-no-throughput` | `4df2823` | ported | `DynamoDb/OnDemandTableAcceptsANewIndexWithNoThroughput.cs` |
| `dynamodb.on-demand-throughput-round-trips-at-create-then-update-changes-both-ceilings` | `4df2823` | ported | `DynamoDb/OnDemandThroughputRoundTripsAtCreateThenUpdateChangesBothCeilings.cs` |
| `dynamodb.on-demand-write-ceiling-throttles-large-puts-rejected` | `8105249` | known gap: DynamoDbThroughput | `DynamoDb/OnDemandWriteCeilingThrottlesLargePutsRejected.cs` |
| `dynamodb.online-gsi-add-echoes-include-projection-with-composite-key` | `abd0811` | ported | `DynamoDb/OnlineGsiAddEchoesIncludeProjectionWithCompositeKey.cs` |
| `dynamodb.oversized-item-to-a-missing-table-not-found-on-put-rejected-on-batch-write` | `4df2823` | ported | `DynamoDb/OversizedItemToAMissingTableNotFoundOnPutRejectedOnBatchWrite.cs` |
| `dynamodb.parallel-scan-segment-co-locates-every-sort-key-under-one-partition-key` | `4df2823` | ported | `DynamoDb/ParallelScanSegmentCoLocatesEverySortKeyUnderOnePartitionKey.cs` |
| `dynamodb.parallel-scan-segments-partition-the-table-exactly-once` | `4df2823` | ported | `DynamoDb/ParallelScanSegmentsPartitionTheTableExactlyOnce.cs` |
| `dynamodb.parallel-scan-totalsegments-4-segments-nest-exactly-inside-totalsegments-2-halves` | `abd0811` | ported | `DynamoDb/ParallelScanTotalsegments4SegmentsNestExactlyInsideTotalsegments2Halves.cs` |
| `dynamodb.partiql-and-classic-api-address-one-item-store` | `4df2823` | ported | `DynamoDb/PartiqlAndClassicApiAddressOneItemStore.cs` |
| `dynamodb.partiql-attribute-exists-on-absent-nested-path-is-false` | `abd0811` | ported | `DynamoDb/PartiqlAttributeExistsOnAbsentNestedPathIsFalse.cs` |
| `dynamodb.partiql-attribute-exists-splits-null-typed-from-missing` | `4df2823` | ported | `DynamoDb/PartiqlAttributeExistsSplitsNullTypedFromMissing.cs` |
| `dynamodb.partiql-contains-and-begins-with-select-exact-matching-set` | `4df2823` | ported | `DynamoDb/PartiqlContainsAndBeginsWithSelectExactMatchingSet.cs` |
| `dynamodb.partiql-delete-noop-on-absent-key-and-update-from-rejected` | `4df2823` | ported | `DynamoDb/PartiqlDeleteNoopOnAbsentKeyAndUpdateFromRejected.cs` |
| `dynamodb.partiql-delete-returning-all-new-rejected` | `4df2823` | ported | `DynamoDb/PartiqlDeleteReturningAllNewRejected.cs` |
| `dynamodb.partiql-delete-returning-modified-clauses-rejected` | `abd0811` | ported | `DynamoDb/PartiqlDeleteReturningModifiedClausesRejected.cs` |
| `dynamodb.partiql-delete-where-attribute-exists-on-nested-map-key` | `f50b34c` | ported | `DynamoDb/PartiqlDeleteWhereAttributeExistsOnNestedMapKey.cs` |
| `dynamodb.partiql-empty-parameter-list-rejected` | `5861b92` | ported | `DynamoDb/PartiqlEmptyParameterListRejected.cs` |
| `dynamodb.partiql-equal-and-not-equal-over-list-map-set-and-mixed-type-in` | `4df2823` | ported | `DynamoDb/PartiqlEqualAndNotEqualOverListMapSetAndMixedTypeIn.cs` |
| `dynamodb.partiql-equal-excludes-stored-null-from-string-operand` | `abd0811` | ported | `DynamoDb/PartiqlEqualExcludesStoredNullFromStringOperand.cs` |
| `dynamodb.partiql-equal-matches-binary-set-and-map-operands-by-value` | `4df2823` | ported | `DynamoDb/PartiqlEqualMatchesBinarySetAndMapOperandsByValue.cs` |
| `dynamodb.partiql-from-clause-path-arity-rejected` | `4df2823` | ported | `DynamoDb/PartiqlFromClausePathArityRejected.cs` |
| `dynamodb.partiql-hash-and-unterminated-block-comment-rejected` | `4df2823` | ported | `DynamoDb/PartiqlHashAndUnterminatedBlockCommentRejected.cs` |
| `dynamodb.partiql-insert-and-update-item-size-boundary-at-409600-bytes` | `4df2823` | ported | `DynamoDb/PartiqlInsertAndUpdateItemSizeBoundaryAt409600Bytes.cs` |
| `dynamodb.partiql-insert-over-one-wcu-throttled-until-on-demand-rejected` | `5861b92` | known gap: DynamoDbThroughput | `DynamoDb/PartiqlInsertOverOneWcuThrottledUntilOnDemandRejected.cs` |
| `dynamodb.partiql-line-and-block-comments-ignored-order-by-asc` | `4df2823` | ported | `DynamoDb/PartiqlLineAndBlockCommentsIgnoredOrderByAsc.cs` |
| `dynamodb.partiql-or-negated-sort-key-branch-runs-and-unions` | `4df2823` | ported | `DynamoDb/PartiqlOrNegatedSortKeyBranchRunsAndUnions.cs` |
| `dynamodb.partiql-ordering-binary-byte-order-and-string-number-cross-type-match` | `4df2823` | ported | `DynamoDb/PartiqlOrderingBinaryByteOrderAndStringNumberCrossTypeMatch.cs` |
| `dynamodb.partiql-partition-key-predicate-is-planned-as-a-query-not-a-scan` | `4df2823` | ported | `DynamoDb/PartiqlPartitionKeyPredicateIsPlannedAsAQueryNotAScan.cs` |
| `dynamodb.partiql-relational-operators-reject-complex-type-operands` | `4df2823` | ported | `DynamoDb/PartiqlRelationalOperatorsRejectComplexTypeOperands.cs` |
| `dynamodb.partiql-select-and-query-agree-on-one-partition` | `4df2823` | ported | `DynamoDb/PartiqlSelectAndQueryAgreeOnOnePartition.cs` |
| `dynamodb.partiql-select-between-in-or-order-by-desc-and-not-equal` | `4df2823` | ported | `DynamoDb/PartiqlSelectBetweenInOrOrderByDescAndNotEqual.cs` |
| `dynamodb.partiql-select-condition-function-forms` | `4df2823` | ported | `DynamoDb/PartiqlSelectConditionFunctionForms.cs` |
| `dynamodb.partiql-select-gsi-include-projection-nonprojected-filter-rejected` | `4df2823` | ported | `DynamoDb/PartiqlSelectGsiIncludeProjectionNonprojectedFilterRejected.cs` |
| `dynamodb.partiql-select-gsi-order-by-sort-key-requires-hash-equality` | `abd0811` | ported | `DynamoDb/PartiqlSelectGsiOrderBySortKeyRequiresHashEquality.cs` |
| `dynamodb.partiql-select-index-qualified-capacity-table-and-index-arms` | `4df2823` | ported | `DynamoDb/PartiqlSelectIndexQualifiedCapacityTableAndIndexArms.cs` |
| `dynamodb.partiql-select-index-qualifier-projection-follows-index-type` | `4df2823` | ported | `DynamoDb/PartiqlSelectIndexQualifierProjectionFollowsIndexType.cs` |
| `dynamodb.partiql-select-index-unprojected-filter-refusal-scoped-to-key-condition` | `4df2823` | ported | `DynamoDb/PartiqlSelectIndexUnprojectedFilterRefusalScopedToKeyCondition.cs` |
| `dynamodb.partiql-select-keys-only-gsi-and-projected-attribute-list-lsi-charge-no-table-arm` | `abd0811` | ported | `DynamoDb/PartiqlSelectKeysOnlyGsiAndProjectedAttributeListLsiChargeNoTableArm.cs` |
| `dynamodb.partiql-select-lsi-keys-only-nonprojected-filter-and-in-between-key-forms` | `4df2823` | ported | `DynamoDb/PartiqlSelectLsiKeysOnlyNonprojectedFilterAndInBetweenKeyForms.cs` |
| `dynamodb.partiql-select-lsi-order-by-sort-key-requires-hash-equality` | `abd0811` | ported | `DynamoDb/PartiqlSelectLsiOrderBySortKeyRequiresHashEquality.cs` |
| `dynamodb.partiql-select-lsi-unprojected-filter-scoping-unkeyed-or-between` | `abd0811` | ported | `DynamoDb/PartiqlSelectLsiUnprojectedFilterScopingUnkeyedOrBetween.cs` |
| `dynamodb.partiql-select-ors-bare-partition-branch-with-negated-sort-key-branch` | `abd0811` | ported | `DynamoDb/PartiqlSelectOrsBarePartitionBranchWithNegatedSortKeyBranch.cs` |
| `dynamodb.partiql-select-projects-nested-map-and-list-paths` | `4df2823` | ported | `DynamoDb/PartiqlSelectProjectsNestedMapAndListPaths.cs` |
| `dynamodb.partiql-select-scan-pages-at-1mb-and-next-token-resumes` | `763441b` | ported | `DynamoDb/PartiqlSelectScanPagesAt1mbAndNextTokenResumes.cs` |
| `dynamodb.partiql-select-through-gsi-qualifier` | `4df2823` | ported | `DynamoDb/PartiqlSelectThroughGsiQualifier.cs` |
| `dynamodb.partiql-select-through-lsi-qualifier` | `4df2823` | ported | `DynamoDb/PartiqlSelectThroughLsiQualifier.cs` |
| `dynamodb.partiql-select-where-in-matches-binary-set-by-value` | `f50b34c` | ported | `DynamoDb/PartiqlSelectWhereInMatchesBinarySetByValue.cs` |
| `dynamodb.partiql-set-add-literal-ss-and-ns` | `4df2823` | ported | `DynamoDb/PartiqlSetAddLiteralSsAndNs.cs` |
| `dynamodb.partiql-set-add-on-absent-item-rejected` | `4df2823` | ported | `DynamoDb/PartiqlSetAddOnAbsentItemRejected.cs` |
| `dynamodb.partiql-set-add-onto-stored-null-attribute-rejected` | `f50b34c` | ported | `DynamoDb/PartiqlSetAddOntoStoredNullAttributeRejected.cs` |
| `dynamodb.partiql-set-add-set-delete-accepted-forms` | `4df2823` | ported | `DynamoDb/PartiqlSetAddSetDeleteAcceptedForms.cs` |
| `dynamodb.partiql-set-add-three-argument-arity-rejected` | `abd0811` | ported | `DynamoDb/PartiqlSetAddThreeArgumentArityRejected.cs` |
| `dynamodb.partiql-set-delete-and-parameter-sets` | `4df2823` | ported | `DynamoDb/PartiqlSetDeleteAndParameterSets.cs` |
| `dynamodb.partiql-set-delete-number-set-literal-from-string-set-rejected` | `abd0811` | ported | `DynamoDb/PartiqlSetDeleteNumberSetLiteralFromStringSetRejected.cs` |
| `dynamodb.partiql-single-quote-literal-escaping` | `4df2823` | ported | `DynamoDb/PartiqlSingleQuoteLiteralEscaping.cs` |
| `dynamodb.partiql-size-and-attribute-type-select-exact-sets-and-reject-incompatible-size` | `4df2823` | ported | `DynamoDb/PartiqlSizeAndAttributeTypeSelectExactSetsAndRejectIncompatibleSize.cs` |
| `dynamodb.partiql-statement-index-key-type-mismatch-rejected` | `abd0811` | ported | `DynamoDb/PartiqlStatementIndexKeyTypeMismatchRejected.cs` |
| `dynamodb.partiql-transaction-failing-its-where-rejected-and-streams-no-insert` | `8105249` | ported | `DynamoDb/PartiqlTransactionFailingItsWhereRejectedAndStreamsNoInsert.cs` |
| `dynamodb.partiql-true-false-null-literals-are-case-insensitive` | `4df2823` | ported | `DynamoDb/PartiqlTrueFalseNullLiteralsAreCaseInsensitive.cs` |
| `dynamodb.partiql-typed-item-insert-update-select-then-deleted-table-refuses-statements` | `4df2823` | ported | `DynamoDb/PartiqlTypedItemInsertUpdateSelectThenDeletedTableRefusesStatements.cs` |
| `dynamodb.partiql-unicode-string-round-trip` | `4df2823` | ported | `DynamoDb/PartiqlUnicodeStringRoundTrip.cs` |
| `dynamodb.partiql-unknown-index-qualifier-rejected` | `4df2823` | ported | `DynamoDb/PartiqlUnknownIndexQualifierRejected.cs` |
| `dynamodb.partiql-unquoted-non-literal-token-as-value-rejected` | `4df2823` | ported | `DynamoDb/PartiqlUnquotedNonLiteralTokenAsValueRejected.cs` |
| `dynamodb.partiql-update-and-delete-returning-images` | `4df2823` | ported | `DynamoDb/PartiqlUpdateAndDeleteReturningImages.cs` |
| `dynamodb.partiql-update-arithmetic-on-null-attribute-rejected` | `5861b92` | ported | `DynamoDb/PartiqlUpdateArithmeticOnNullAttributeRejected.cs` |
| `dynamodb.partiql-update-arithmetic-on-stored-number-set-rejected` | `f50b34c` | ported | `DynamoDb/PartiqlUpdateArithmeticOnStoredNumberSetRejected.cs` |
| `dynamodb.partiql-update-arithmetic-on-string-set-rejected` | `f50b34c` | ported | `DynamoDb/PartiqlUpdateArithmeticOnStringSetRejected.cs` |
| `dynamodb.partiql-update-contending-with-transactions-refused-only-as-conflict` | `f50b34c` | ported | `DynamoDb/PartiqlUpdateContendingWithTransactionsRefusedOnlyAsConflict.cs` |
| `dynamodb.partiql-update-delete-attribute-exists-condition` | `4df2823` | ported | `DynamoDb/PartiqlUpdateDeleteAttributeExistsCondition.cs` |
| `dynamodb.partiql-update-from-first-clause-order-runs-as-write` | `4df2823` | ported | `DynamoDb/PartiqlUpdateFromFirstClauseOrderRunsAsWrite.cs` |
| `dynamodb.partiql-update-growth-past-400kb-matches-update-item` | `4df2823` | ported | `DynamoDb/PartiqlUpdateGrowthPast400kbMatchesUpdateItem.cs` |
| `dynamodb.partiql-update-list-append-on-stored-boolean-rejected` | `f50b34c` | ported | `DynamoDb/PartiqlUpdateListAppendOnStoredBooleanRejected.cs` |
| `dynamodb.partiql-update-modified-images-empty-for-absent-half` | `4df2823` | ported | `DynamoDb/PartiqlUpdateModifiedImagesEmptyForAbsentHalf.cs` |
| `dynamodb.partiql-update-negative-list-index-rejected` | `4df2823` | ported | `DynamoDb/PartiqlUpdateNegativeListIndexRejected.cs` |
| `dynamodb.partiql-update-nested-path-under-stored-boolean-rejected` | `f50b34c` | ported | `DynamoDb/PartiqlUpdateNestedPathUnderStoredBooleanRejected.cs` |
| `dynamodb.partiql-update-remove-list-index-on-binary-set-rejected` | `f50b34c` | ported | `DynamoDb/PartiqlUpdateRemoveListIndexOnBinarySetRejected.cs` |
| `dynamodb.partiql-update-returning-modified-images-on-nested-paths` | `4df2823` | ported | `DynamoDb/PartiqlUpdateReturningModifiedImagesOnNestedPaths.cs` |
| `dynamodb.partiql-update-returning-modified-images-over-list-indices` | `4df2823` | ported | `DynamoDb/PartiqlUpdateReturningModifiedImagesOverListIndices.cs` |
| `dynamodb.partiql-update-returning-modified-old-images-over-list-indices` | `abd0811` | ported | `DynamoDb/PartiqlUpdateReturningModifiedOldImagesOverListIndices.cs` |
| `dynamodb.partiql-update-set-delete-on-stored-number-rejected` | `f50b34c` | ported | `DynamoDb/PartiqlUpdateSetDeleteOnStoredNumberRejected.cs` |
| `dynamodb.partiql-update-set-list-append-non-list-literal-operand-rejected` | `4df2823` | ported | `DynamoDb/PartiqlUpdateSetListAppendNonListLiteralOperandRejected.cs` |
| `dynamodb.partiql-update-set-literal-and-set-add-reject-mixed-type-set-members` | `4df2823` | ported | `DynamoDb/PartiqlUpdateSetLiteralAndSetAddRejectMixedTypeSetMembers.cs` |
| `dynamodb.partiql-update-set-remove-nested-map-and-list-paths` | `4df2823` | ported | `DynamoDb/PartiqlUpdateSetRemoveNestedMapAndListPaths.cs` |
| `dynamodb.partiql-update-set-subtraction-applies-and-multiply-divide-rejected` | `4df2823` | ported | `DynamoDb/PartiqlUpdateSetSubtractionAppliesAndMultiplyDivideRejected.cs` |
| `dynamodb.partiql-update-where-and-updateitem-condition-expression-agree-on-equal-and-not-equal-for-list-and-map` | `abd0811` | ported | `DynamoDb/PartiqlUpdateWhereAndUpdateitemConditionExpressionAgreeOnEqualAndNotEqualForListAndMap.cs` |
| `dynamodb.partiql-update-where-and-updateitem-condition-expression-agree-on-equal-and-not-equal-for-sets-and-null` | `abd0811` | ported | `DynamoDb/PartiqlUpdateWhereAndUpdateitemConditionExpressionAgreeOnEqualAndNotEqualForSetsAndNull.cs` |
| `dynamodb.partiql-update-where-and-updateitem-condition-expression-agree-on-set-and-map-equality` | `4df2823` | ported | `DynamoDb/PartiqlUpdateWhereAndUpdateitemConditionExpressionAgreeOnSetAndMapEquality.cs` |
| `dynamodb.partiql-update-where-attribute-type-binary-and-binary-set-gate-the-write` | `8105249` | ported | `DynamoDb/PartiqlUpdateWhereAttributeTypeBinaryAndBinarySetGateTheWrite.cs` |
| `dynamodb.partiql-update-where-attribute-type-number-set-gates-the-write` | `f50b34c` | ported | `DynamoDb/PartiqlUpdateWhereAttributeTypeNumberSetGatesTheWrite.cs` |
| `dynamodb.partiql-update-where-begins-with-binary-prefix-gates-the-write` | `8105249` | ported | `DynamoDb/PartiqlUpdateWhereBeginsWithBinaryPrefixGatesTheWrite.cs` |
| `dynamodb.partiql-update-where-begins-with-map-parameter-rejected` | `8105249` | ported | `DynamoDb/PartiqlUpdateWhereBeginsWithMapParameterRejected.cs` |
| `dynamodb.partiql-update-where-begins-with-number-parameter-rejected` | `8105249` | ported | `DynamoDb/PartiqlUpdateWhereBeginsWithNumberParameterRejected.cs` |
| `dynamodb.partiql-update-where-begins-with-number-set-parameter-rejected` | `8105249` | ported | `DynamoDb/PartiqlUpdateWhereBeginsWithNumberSetParameterRejected.cs` |
| `dynamodb.partiql-update-where-begins-with-on-stored-string-set-rejected` | `8105249` | ported | `DynamoDb/PartiqlUpdateWhereBeginsWithOnStoredStringSetRejected.cs` |
| `dynamodb.partiql-update-where-contains-on-binary-attribute-matches-byte-run` | `8105249` | ported | `DynamoDb/PartiqlUpdateWhereContainsOnBinaryAttributeMatchesByteRun.cs` |
| `dynamodb.partiql-update-where-contains-string-set-substring-rejected` | `f50b34c` | ported | `DynamoDb/PartiqlUpdateWhereContainsStringSetSubstringRejected.cs` |
| `dynamodb.partiql-update-where-is-missing-is-false-on-stored-map-and-empty-string` | `8105249` | ported | `DynamoDb/PartiqlUpdateWhereIsMissingIsFalseOnStoredMapAndEmptyString.cs` |
| `dynamodb.partiql-update-where-ors-bare-partition-branch-with-negated-sort-key-branch-rejected` | `abd0811` | ported | `DynamoDb/PartiqlUpdateWhereOrsBarePartitionBranchWithNegatedSortKeyBranchRejected.cs` |
| `dynamodb.partiql-vector-of-wrong-dimension-rejected` | `8105249` | ported | `DynamoDb/PartiqlVectorOfWrongDimensionRejected.cs` |
| `dynamodb.partiql-write-and-transaction-condition-function-ccf` | `4df2823` | ported | `DynamoDb/PartiqlWriteAndTransactionConditionFunctionCcf.cs` |
| `dynamodb.partiql-write-through-index-qualifier-rejected` | `4df2823` | ported | `DynamoDb/PartiqlWriteThroughIndexQualifierRejected.cs` |
| `dynamodb.pitr-disable-naming-a-recovery-period-rejected-and-pitr-stays-enabled` | `763441b` | ported | `DynamoDb/PitrDisableNamingARecoveryPeriodRejectedAndPitrStaysEnabled.cs` |
| `dynamodb.pitr-recovery-period-one-day-accepted-zero-rejected` | `763441b` | ported | `DynamoDb/PitrRecoveryPeriodOneDayAcceptedZeroRejected.cs` |
| `dynamodb.pitr-recovery-period-zero-rejected-one-day-accepted-and-kept` | `763441b` | ported | `DynamoDb/PitrRecoveryPeriodZeroRejectedOneDayAcceptedAndKept.cs` |
| `dynamodb.plain-write-racing-a-transaction-rejected` | `4df2823` | ported | `DynamoDb/PlainWriteRacingATransactionRejected.cs` |
| `dynamodb.point-in-time-export-restore-workflow` | `4df2823` | not ported | S3 (exports and imports) |
| `dynamodb.projection-expression` | `4df2823` | ported | `DynamoDb/ProjectionExpression.cs` |
| `dynamodb.projection-expression-does-not-reduce-get-item-and-query-consumed-capacity` | `4df2823` | ported | `DynamoDb/ProjectionExpressionDoesNotReduceGetItemAndQueryConsumedCapacity.cs` |
| `dynamodb.projection-list-index-out-of-range-null-element-and-nested-list` | `4df2823` | ported | `DynamoDb/ProjectionListIndexOutOfRangeNullElementAndNestedList.cs` |
| `dynamodb.projection-list-indices-compact-in-index-order` | `4df2823` | ported | `DynamoDb/ProjectionListIndicesCompactInIndexOrder.cs` |
| `dynamodb.projection-negative-list-index-rejected-across-read-operations` | `4df2823` | ported | `DynamoDb/ProjectionNegativeListIndexRejectedAcrossReadOperations.cs` |
| `dynamodb.projection-nested-map-path-returns-leaf-under-parent` | `4df2823` | ported | `DynamoDb/ProjectionNestedMapPathReturnsLeafUnderParent.cs` |
| `dynamodb.projection-overlap-path-order-and-list-index-rendering-rejected` | `4df2823` | ported | `DynamoDb/ProjectionOverlapPathOrderAndListIndexRenderingRejected.cs` |
| `dynamodb.projection-overlap-rejected-on-query-batch-and-transact-get` | `4df2823` | ported | `DynamoDb/ProjectionOverlapRejectedOnQueryBatchAndTransactGet.cs` |
| `dynamodb.projection-overlapping-document-paths-rejected` | `4df2823` | ported | `DynamoDb/ProjectionOverlappingDocumentPathsRejected.cs` |
| `dynamodb.projection-shared-list-index-and-nested-map-merge-across-read-operations` | `4df2823` | ported | `DynamoDb/ProjectionSharedListIndexAndNestedMapMergeAcrossReadOperations.cs` |
| `dynamodb.projection-shared-list-index-merges-into-one-element` | `4df2823` | ported | `DynamoDb/ProjectionSharedListIndexMergesIntoOneElement.cs` |
| `dynamodb.projection-update-and-query-filter-expressions-accepted-at-4096-bytes` | `4df2823` | ported | `DynamoDb/ProjectionUpdateAndQueryFilterExpressionsAcceptedAt4096Bytes.cs` |
| `dynamodb.provisioned-table-rejects-a-switch-with-no-throughput` | `4df2823` | ported | `DynamoDb/ProvisionedTableRejectsASwitchWithNoThroughput.cs` |
| `dynamodb.provisioned-table-rejects-an-on-demand-throughput-ceiling` | `4df2823` | ported | `DynamoDb/ProvisionedTableRejectsAnOnDemandThroughputCeiling.cs` |
| `dynamodb.provisioned-throughput-exceeded-enforced-across-reads` | `4df2823` | known gap: DynamoDbThroughput | `DynamoDb/ProvisionedThroughputExceededEnforcedAcrossReads.cs` |
| `dynamodb.provisioned-throughput-on-pay-per-request` | `4df2823` | ported | `DynamoDb/ProvisionedThroughputOnPayPerRequest.cs` |
| `dynamodb.provisioned-write-throttle-reason-and-metric-agreement-rejected` | `4df2823` | not ported | CloudWatch metrics |
| `dynamodb.put-and-delete-item-reject-return-values-all-new` | `4df2823` | ported | `DynamoDb/PutAndDeleteItemRejectReturnValuesAllNew.cs` |
| `dynamodb.put-batch-write-update-index-key-empty-value-rejected` | `4df2823` | ported | `DynamoDb/PutBatchWriteUpdateIndexKeyEmptyValueRejected.cs` |
| `dynamodb.put-get-all-scalar-types` | `4df2823` | ported | `DynamoDb/PutGetAllScalarTypes.cs` |
| `dynamodb.put-get-binary-blob-round-trip` | `4df2823` | ported | `DynamoDb/PutGetBinaryBlobRoundTrip.cs` |
| `dynamodb.put-get-collection-types` | `4df2823` | ported | `DynamoDb/PutGetCollectionTypes.cs` |
| `dynamodb.put-get-empty-vs-absent-attribute-preserved` | `4df2823` | ported | `DynamoDb/PutGetEmptyVsAbsentAttributePreserved.cs` |
| `dynamodb.put-get-numeric-high-precision-round-trip` | `4df2823` | ported | `DynamoDb/PutGetNumericHighPrecisionRoundTrip.cs` |
| `dynamodb.put-get-roundtrip-string` | `4df2823` | ported | `DynamoDb/PutGetRoundtripString.cs` |
| `dynamodb.put-get-unicode-string-round-trip` | `4df2823` | ported | `DynamoDb/PutGetUnicodeStringRoundTrip.cs` |
| `dynamodb.put-item-and-batch-write-item-binary-item-size-boundary-raw-bytes` | `4df2823` | ported | `DynamoDb/PutItemAndBatchWriteItemBinaryItemSizeBoundaryRawBytes.cs` |
| `dynamodb.put-item-and-batch-write-item-item-size-boundary` | `4df2823` | ported | `DynamoDb/PutItemAndBatchWriteItemItemSizeBoundary.cs` |
| `dynamodb.put-item-and-batch-write-item-multibyte-string-size-utf8-bytes` | `4df2823` | ported | `DynamoDb/PutItemAndBatchWriteItemMultibyteStringSizeUtf8Bytes.cs` |
| `dynamodb.put-item-and-batch-write-item-size-limit-includes-all-projected-lsi-entry` | `4df2823` | ported | `DynamoDb/PutItemAndBatchWriteItemSizeLimitIncludesAllProjectedLsiEntry.cs` |
| `dynamodb.put-item-and-search-vectors-return-consumed-capacity-invalid-enum-rejected` | `4df2823` | ported | `DynamoDb/PutItemAndSearchVectorsReturnConsumedCapacityInvalidEnumRejected.cs` |
| `dynamodb.put-item-attribute-name-limit-counts-utf8-bytes-rejected` | `763441b` | ported | `DynamoDb/PutItemAttributeNameLimitCountsUtf8BytesRejected.cs` |
| `dynamodb.put-item-before-a-new-table-is-active-rejected` | `763441b` | ported | `DynamoDb/PutItemBeforeANewTableIsActiveRejected.cs` |
| `dynamodb.put-item-binary-set-zero-length-member-round-trips` | `4df2823` | ported | `DynamoDb/PutItemBinarySetZeroLengthMemberRoundTrips.cs` |
| `dynamodb.put-item-condition-attribute-exists-and-contains-set-member` | `abd0811` | ported | `DynamoDb/PutItemConditionAttributeExistsAndContainsSetMember.cs` |
| `dynamodb.put-item-condition-begins-with-list-prefix-rejected` | `8105249` | ported | `DynamoDb/PutItemConditionBeginsWithListPrefixRejected.cs` |
| `dynamodb.put-item-condition-begins-with-number-operand-rejected` | `8105249` | ported | `DynamoDb/PutItemConditionBeginsWithNumberOperandRejected.cs` |
| `dynamodb.put-item-condition-expression-between-true-and-false` | `abd0811` | ported | `DynamoDb/PutItemConditionExpressionBetweenTrueAndFalse.cs` |
| `dynamodb.put-item-condition-expression-equality-n-attribute-vs-s-value-evaluates-false` | `abd0811` | ported | `DynamoDb/PutItemConditionExpressionEqualityNAttributeVsSValueEvaluatesFalse.cs` |
| `dynamodb.put-item-condition-in-operator-number-list-and-map-structural-equality` | `abd0811` | ported | `DynamoDb/PutItemConditionInOperatorNumberListAndMapStructuralEquality.cs` |
| `dynamodb.put-item-condition-name-substitute-over-65535-characters-rejected` | `8105249` | ported | `DynamoDb/PutItemConditionNameSubstituteOver65535CharactersRejected.cs` |
| `dynamodb.put-item-condition-nested-document-paths-and-functions-rejected` | `4df2823` | ported | `DynamoDb/PutItemConditionNestedDocumentPathsAndFunctionsRejected.cs` |
| `dynamodb.put-item-condition-nested-document-paths-and-functions-that-hold` | `4df2823` | ported | `DynamoDb/PutItemConditionNestedDocumentPathsAndFunctionsThatHold.cs` |
| `dynamodb.put-item-condition-three-level-path-list-index-and-nested-comparison-hold` | `abd0811` | ported | `DynamoDb/PutItemConditionThreeLevelPathListIndexAndNestedComparisonHold.cs` |
| `dynamodb.put-item-condition-three-level-path-list-index-and-nested-comparison-rejected` | `abd0811` | ported | `DynamoDb/PutItemConditionThreeLevelPathListIndexAndNestedComparisonRejected.cs` |
| `dynamodb.put-item-consumed-capacity-pins-1024-byte-boundary-and-overwrite-follows-larger-image` | `abd0811` | ported | `DynamoDb/PutItemConsumedCapacityPins1024ByteBoundaryAndOverwriteFollowsLargerImage.cs` |
| `dynamodb.put-item-consumed-capacity-sums-table-and-index-arms` | `4df2823` | ported | `DynamoDb/PutItemConsumedCapacitySumsTableAndIndexArms.cs` |
| `dynamodb.put-item-default-response-omits-attributes` | `4df2823` | ported | `DynamoDb/PutItemDefaultResponseOmitsAttributes.cs` |
| `dynamodb.put-item-fractional-and-negative-hash-key-omits-consumed-capacity` | `4df2823` | ported | `DynamoDb/PutItemFractionalAndNegativeHashKeyOmitsConsumedCapacity.cs` |
| `dynamodb.put-item-gsi-key-type-mismatch-rejected` | `4df2823` | ported | `DynamoDb/PutItemGsiKeyTypeMismatchRejected.cs` |
| `dynamodb.put-item-key-type-mismatch-rejected` | `4df2823` | ported | `DynamoDb/PutItemKeyTypeMismatchRejected.cs` |
| `dynamodb.put-item-list-holding-string-set-sole-empty-string-member-round-trips` | `abd0811` | ported | `DynamoDb/PutItemListHoldingStringSetSoleEmptyStringMemberRoundTrips.cs` |
| `dynamodb.put-item-list-holding-string-set-two-empty-string-members-rejected-as-duplicate` | `abd0811` | ported | `DynamoDb/PutItemListHoldingStringSetTwoEmptyStringMembersRejectedAsDuplicate.cs` |
| `dynamodb.put-item-nested-map-key-byte-limit-rejected` | `5861b92` | ported | `DynamoDb/PutItemNestedMapKeyByteLimitRejected.cs` |
| `dynamodb.put-item-nested-map-set-and-number-list-contents-count-toward-item-size-limit` | `4df2823` | ported | `DynamoDb/PutItemNestedMapSetAndNumberListContentsCountTowardItemSizeLimit.cs` |
| `dynamodb.put-item-nested-set-in-list-or-map-empty-rejected-empty-string-member-round-trips` | `4df2823` | ported | `DynamoDb/PutItemNestedSetInListOrMapEmptyRejectedEmptyStringMemberRoundTrips.cs` |
| `dynamodb.put-item-not-attribute-exists-condition-on-new-key` | `abd0811` | ported | `DynamoDb/PutItemNotAttributeExistsConditionOnNewKey.cs` |
| `dynamodb.put-item-number-precision-exceeds-limit-rejected` | `4df2823` | ported | `DynamoDb/PutItemNumberPrecisionExceedsLimitRejected.cs` |
| `dynamodb.put-item-omitting-a-gsi-key-is-a-sparse-write` | `4df2823` | ported | `DynamoDb/PutItemOmittingAGsiKeyIsASparseWrite.cs` |
| `dynamodb.put-item-on-a-creating-table-rejected-until-active` | `763441b` | ported | `DynamoDb/PutItemOnACreatingTableRejectedUntilActive.cs` |
| `dynamodb.put-item-on-deleting-table-rejected` | `4df2823` | ported | `DynamoDb/PutItemOnDeletingTableRejected.cs` |
| `dynamodb.put-item-oversized-overwrite-rejected-ignoring-existing-image` | `4df2823` | ported | `DynamoDb/PutItemOversizedOverwriteRejectedIgnoringExistingImage.cs` |
| `dynamodb.put-item-overwrite-consumed-capacity-follows-larger-item-image` | `4df2823` | ported | `DynamoDb/PutItemOverwriteConsumedCapacityFollowsLargerItemImage.cs` |
| `dynamodb.put-item-overwrite-replaces-item` | `4df2823` | ported | `DynamoDb/PutItemOverwriteReplacesItem.cs` |
| `dynamodb.put-item-racing-write-transaction-any-refusal-is-transaction-conflict` | `f50b34c` | known gap: DynamoDbTransactionConflicts | `DynamoDb/PutItemRacingWriteTransactionAnyRefusalIsTransactionConflict.cs` |
| `dynamodb.put-item-refused-until-new-table-is-active-rejected` | `763441b` | ported | `DynamoDb/PutItemRefusedUntilNewTableIsActiveRejected.cs` |
| `dynamodb.put-item-replacing-an-item-streams-the-dropped-attributes-only-in-the-old-image` | `5861b92` | ported | `DynamoDb/PutItemReplacingAnItemStreamsTheDroppedAttributesOnlyInTheOldImage.cs` |
| `dynamodb.put-item-return-consumed-capacity-indexes-on-table-with-no-secondary-indexes` | `abd0811` | ported | `DynamoDb/PutItemReturnConsumedCapacityIndexesOnTableWithNoSecondaryIndexes.cs` |
| `dynamodb.put-item-sent-while-table-creating-is-stored-only-if-accepted` | `763441b` | ported | `DynamoDb/PutItemSentWhileTableCreatingIsStoredOnlyIfAccepted.cs` |
| `dynamodb.put-item-sparse-write-charges-no-index-capacity` | `4df2823` | ported | `DynamoDb/PutItemSparseWriteChargesNoIndexCapacity.cs` |
| `dynamodb.put-item-two-empty-members-in-ss-and-bs-rejected-as-duplicate-collections` | `4df2823` | ported | `DynamoDb/PutItemTwoEmptyMembersInSsAndBsRejectedAsDuplicateCollections.cs` |
| `dynamodb.put-item-type-mismatch-on-second-gsi-sort-component-rejected` | `763441b` | ported | `DynamoDb/PutItemTypeMismatchOnSecondGsiSortComponentRejected.cs` |
| `dynamodb.put-item-vector-hash-search-schema-missing-vs-empty-string` | `4df2823` | ported | `DynamoDb/PutItemVectorHashSearchSchemaMissingVsEmptyString.cs` |
| `dynamodb.put-item-vector-index-charged-only-when-projection-changes` | `4df2823` | ported | `DynamoDb/PutItemVectorIndexChargedOnlyWhenProjectionChanges.cs` |
| `dynamodb.put-item-vector-of-wrong-dimension-rejected` | `4df2823` | ported | `DynamoDb/PutItemVectorOfWrongDimensionRejected.cs` |
| `dynamodb.put-item-vector-write-validation-and-search-projection` | `4df2823` | ported | `DynamoDb/PutItemVectorWriteValidationAndSearchProjection.cs` |
| `dynamodb.put-resource-policy-again-inside-settle-window-rejected` | `763441b` | ported | `DynamoDb/PutResourcePolicyAgainInsideSettleWindowRejected.cs` |
| `dynamodb.put-resource-policy-oversized` | `4df2823` | ported | `DynamoDb/PutResourcePolicyOversized.cs` |
| `dynamodb.put-resource-policy-revision-id-conflict-rejected` | `4df2823` | ported | `DynamoDb/PutResourcePolicyRevisionIdConflictRejected.cs` |
| `dynamodb.put-return-values-all-old` | `4df2823` | ported | `DynamoDb/PutReturnValuesAllOld.cs` |
| `dynamodb.put-update-delete-item-return-consumed-capacity-invalid-enum-rejected` | `4df2823` | ported | `DynamoDb/PutUpdateDeleteItemReturnConsumedCapacityInvalidEnumRejected.cs` |
| `dynamodb.putitem-condition-attribute-type-matches-bool-null-string-binary-set` | `abd0811` | ported | `DynamoDb/PutitemConditionAttributeTypeMatchesBoolNullStringBinarySet.cs` |
| `dynamodb.putitem-condition-begins-with-ns-ss-contains-and-size-between-gate-the-write` | `abd0811` | ported | `DynamoDb/PutitemConditionBeginsWithNsSsContainsAndSizeBetweenGateTheWrite.cs` |
| `dynamodb.putitem-condition-comparison-on-missing-attribute` | `4df2823` | ported | `DynamoDb/PutitemConditionComparisonOnMissingAttribute.cs` |
| `dynamodb.putitem-condition-contains-binary-set-member-gates-the-write` | `abd0811` | ported | `DynamoDb/PutitemConditionContainsBinarySetMemberGatesTheWrite.cs` |
| `dynamodb.putitem-condition-contains-partial-map-in-list-is-false` | `abd0811` | ported | `DynamoDb/PutitemConditionContainsPartialMapInListIsFalse.cs` |
| `dynamodb.putitem-condition-expression-and-or-not-precedence` | `4df2823` | ported | `DynamoDb/PutitemConditionExpressionAndOrNotPrecedence.cs` |
| `dynamodb.putitem-condition-expression-le-lt-ge-ordering-operators` | `abd0811` | ported | `DynamoDb/PutitemConditionExpressionLeLtGeOrderingOperators.cs` |
| `dynamodb.putitem-condition-not-over-attribute-exists-and-less-than-boundary` | `abd0811` | ported | `DynamoDb/PutitemConditionNotOverAttributeExistsAndLessThanBoundary.cs` |
| `dynamodb.putitem-condition-size-of-missing-attribute-evaluates-false` | `abd0811` | ported | `DynamoDb/PutitemConditionSizeOfMissingAttributeEvaluatesFalse.cs` |
| `dynamodb.putitem-not-contains-condition-gates-the-write` | `4df2823` | ported | `DynamoDb/PutitemNotContainsConditionGatesTheWrite.cs` |
| `dynamodb.query-and-put-item-placeholder-and-reserved-word-validation` | `4df2823` | ported | `DynamoDb/QueryAndPutItemPlaceholderAndReservedWordValidation.cs` |
| `dynamodb.query-and-update-item-placeholders-without-an-expression-rejected` | `4df2823` | ported | `DynamoDb/QueryAndUpdateItemPlaceholdersWithoutAnExpressionRejected.cs` |
| `dynamodb.query-attribute-type-filter-selects-collection-and-null-types` | `abd0811` | ported | `DynamoDb/QueryAttributeTypeFilterSelectsCollectionAndNullTypes.cs` |
| `dynamodb.query-base-table-exclusive-start-key-partition-key-type-mismatch-rejected` | `abd0811` | ported | `DynamoDb/QueryBaseTableExclusiveStartKeyPartitionKeyTypeMismatchRejected.cs` |
| `dynamodb.query-base-table-primary-key-in-filter-expression-rejected` | `4df2823` | ported | `DynamoDb/QueryBaseTablePrimaryKeyInFilterExpressionRejected.cs` |
| `dynamodb.query-begins-with` | `4df2823` | ported | `DynamoDb/QueryBeginsWith.cs` |
| `dynamodb.query-capacity-gsi-rejects-consistent-read-lsi-accepts-it` | `4df2823` | ported | `DynamoDb/QueryCapacityGsiRejectsConsistentReadLsiAcceptsIt.cs` |
| `dynamodb.query-exclusive-start-key-never-written-item-returns-empty-page-and-missing-sort-key-rejected` | `abd0811` | ported | `DynamoDb/QueryExclusiveStartKeyNeverWrittenItemReturnsEmptyPageAndMissingSortKeyRejected.cs` |
| `dynamodb.query-filter-and-binds-tighter-than-or` | `abd0811` | ported | `DynamoDb/QueryFilterAndBindsTighterThanOr.cs` |
| `dynamodb.query-filter-attribute-exists-and-contains-compound` | `abd0811` | ported | `DynamoDb/QueryFilterAttributeExistsAndContainsCompound.cs` |
| `dynamodb.query-filter-attribute-type-with-an-unknown-type-name-rejected` | `abd0811` | ported | `DynamoDb/QueryFilterAttributeTypeWithAnUnknownTypeNameRejected.cs` |
| `dynamodb.query-filter-begins-with-binary-attribute` | `abd0811` | ported | `DynamoDb/QueryFilterBeginsWithBinaryAttribute.cs` |
| `dynamodb.query-filter-begins-with-non-string-binary-operand-rejected` | `abd0811` | ported | `DynamoDb/QueryFilterBeginsWithNonStringBinaryOperandRejected.cs` |
| `dynamodb.query-filter-between-chains-with-and` | `abd0811` | ported | `DynamoDb/QueryFilterBetweenChainsWithAnd.cs` |
| `dynamodb.query-filter-contains-binary-set-selects-exact-member` | `abd0811` | ported | `DynamoDb/QueryFilterContainsBinarySetSelectsExactMember.cs` |
| `dynamodb.query-filter-contains-empty-string-set-member-matches-the-holder` | `abd0811` | ported | `DynamoDb/QueryFilterContainsEmptyStringSetMemberMatchesTheHolder.cs` |
| `dynamodb.query-filter-contains-ns-member-type-strict` | `abd0811` | ported | `DynamoDb/QueryFilterContainsNsMemberTypeStrict.cs` |
| `dynamodb.query-filter-contains-on-list-by-element-type` | `abd0811` | ported | `DynamoDb/QueryFilterContainsOnListByElementType.cs` |
| `dynamodb.query-filter-dangling-logical-operator-rejected` | `abd0811` | ported | `DynamoDb/QueryFilterDanglingLogicalOperatorRejected.cs` |
| `dynamodb.query-filter-expression` | `4df2823` | ported | `DynamoDb/QueryFilterExpression.cs` |
| `dynamodb.query-filter-expression-between-reversed-bounds-rejected` | `4df2823` | ported | `DynamoDb/QueryFilterExpressionBetweenReversedBoundsRejected.cs` |
| `dynamodb.query-filter-expression-in-operator-empty-list-rejected` | `abd0811` | ported | `DynamoDb/QueryFilterExpressionInOperatorEmptyListRejected.cs` |
| `dynamodb.query-filter-expression-in-operator-with-101-operands-rejected` | `4df2823` | ported | `DynamoDb/QueryFilterExpressionInOperatorWith101OperandsRejected.cs` |
| `dynamodb.query-filter-expression-never-and-partly-matching-costs-nothing` | `4df2823` | ported | `DynamoDb/QueryFilterExpressionNeverAndPartlyMatchingCostsNothing.cs` |
| `dynamodb.query-filter-expression-null-type-equality` | `abd0811` | ported | `DynamoDb/QueryFilterExpressionNullTypeEquality.cs` |
| `dynamodb.query-filter-expression-number-comparators-and-in` | `abd0811` | ported | `DynamoDb/QueryFilterExpressionNumberComparatorsAndIn.cs` |
| `dynamodb.query-filter-expression-operators-match-scan-twin-in-partition` | `4df2823` | ported | `DynamoDb/QueryFilterExpressionOperatorsMatchScanTwinInPartition.cs` |
| `dynamodb.query-filter-expression-ordering-comparison-non-orderable-operand-rejected` | `abd0811` | ported | `DynamoDb/QueryFilterExpressionOrderingComparisonNonOrderableOperandRejected.cs` |
| `dynamodb.query-filter-expression-parentheses-and-document-paths` | `4df2823` | ported | `DynamoDb/QueryFilterExpressionParenthesesAndDocumentPaths.cs` |
| `dynamodb.query-filter-expression-redundant-parentheses-rejected` | `4df2823` | ported | `DynamoDb/QueryFilterExpressionRedundantParenthesesRejected.cs` |
| `dynamodb.query-filter-expression-undefined-value-rejected-over-a-1mb-partition` | `4df2823` | ported | `DynamoDb/QueryFilterExpressionUndefinedValueRejectedOverA1mbPartition.cs` |
| `dynamodb.query-filter-in-matches-number-set-attribute-by-set-equality` | `f50b34c` | ported | `DynamoDb/QueryFilterInMatchesNumberSetAttributeBySetEquality.cs` |
| `dynamodb.query-filter-in-on-binary-set-selects-equal-sets-only` | `f50b34c` | ported | `DynamoDb/QueryFilterInOnBinarySetSelectsEqualSetsOnly.cs` |
| `dynamodb.query-filter-legacy-ands-by-default-ors-under-conditional-operator` | `4df2823` | ported | `DynamoDb/QueryFilterLegacyAndsByDefaultOrsUnderConditionalOperator.cs` |
| `dynamodb.query-filter-legacy-comparison-operators-beyond-eq` | `4df2823` | ported | `DynamoDb/QueryFilterLegacyComparisonOperatorsBeyondEq.cs` |
| `dynamodb.query-filter-legacy-not-null-with-value-list-rejected` | `4df2823` | ported | `DynamoDb/QueryFilterLegacyNotNullWithValueListRejected.cs` |
| `dynamodb.query-filter-name-substitute-over-65535-characters-rejected` | `8105249` | ported | `DynamoDb/QueryFilterNameSubstituteOver65535CharactersRejected.cs` |
| `dynamodb.query-filter-nested-map-list-paths-and-number-index` | `abd0811` | ported | `DynamoDb/QueryFilterNestedMapListPathsAndNumberIndex.cs` |
| `dynamodb.query-filter-not-begins-with-or-precedence` | `abd0811` | ported | `DynamoDb/QueryFilterNotBeginsWithOrPrecedence.cs` |
| `dynamodb.query-filter-not-over-missing-attribute-equality` | `abd0811` | ported | `DynamoDb/QueryFilterNotOverMissingAttributeEquality.cs` |
| `dynamodb.query-gsi-and-lsi-filter-on-base-table-sort-key-accepted` | `abd0811` | ported | `DynamoDb/QueryGsiAndLsiFilterOnBaseTableSortKeyAccepted.cs` |
| `dynamodb.query-gsi-begins-with-on-non-final-sort-component-rejected` | `763441b` | ported | `DynamoDb/QueryGsiBeginsWithOnNonFinalSortComponentRejected.cs` |
| `dynamodb.query-gsi-four-range-key-schema-orders-narrows-and-reverses` | `4df2823` | ported | `DynamoDb/QueryGsiFourRangeKeySchemaOrdersNarrowsAndReverses.cs` |
| `dynamodb.query-gsi-four-range-key-schema-skipping-two-attributes-rejected` | `4df2823` | ported | `DynamoDb/QueryGsiFourRangeKeySchemaSkippingTwoAttributesRejected.cs` |
| `dynamodb.query-gsi-multi-range-key-schema-requires-equality-prefix` | `4df2823` | ported | `DynamoDb/QueryGsiMultiRangeKeySchemaRequiresEqualityPrefix.cs` |
| `dynamodb.query-gsi-two-hash-one-range-key-exclusive-start-key-missing-an-attribute-rejected` | `abd0811` | ported | `DynamoDb/QueryGsiTwoHashOneRangeKeyExclusiveStartKeyMissingAnAttributeRejected.cs` |
| `dynamodb.query-gsi-two-hash-one-range-key-limit-pages-last-evaluated-key` | `abd0811` | ported | `DynamoDb/QueryGsiTwoHashOneRangeKeyLimitPagesLastEvaluatedKey.cs` |
| `dynamodb.query-indexes-capacity-sums-bytes-once-across-table-gsi-and-lsi` | `4df2823` | ported | `DynamoDb/QueryIndexesCapacitySumsBytesOnceAcrossTableGsiAndLsi.cs` |
| `dynamodb.query-key-condition` | `4df2823` | ported | `DynamoDb/QueryKeyCondition.cs` |
| `dynamodb.query-key-condition-clause-order-matches-across-operators` | `abd0811` | ported | `DynamoDb/QueryKeyConditionClauseOrderMatchesAcrossOperators.cs` |
| `dynamodb.query-key-condition-document-path-forms-and-reserved-head-rejected` | `4df2823` | ported | `DynamoDb/QueryKeyConditionDocumentPathFormsAndReservedHeadRejected.cs` |
| `dynamodb.query-key-condition-duplicate-sort-key-clause-and-nested-path-rejected` | `4df2823` | ported | `DynamoDb/QueryKeyConditionDuplicateSortKeyClauseAndNestedPathRejected.cs` |
| `dynamodb.query-key-condition-empty-string-key-value-rejected` | `abd0811` | ported | `DynamoDb/QueryKeyConditionEmptyStringKeyValueRejected.cs` |
| `dynamodb.query-key-condition-expression-contains-function-rejected` | `abd0811` | ported | `DynamoDb/QueryKeyConditionExpressionContainsFunctionRejected.cs` |
| `dynamodb.query-key-condition-expression-third-predicate-rejected` | `4df2823` | ported | `DynamoDb/QueryKeyConditionExpressionThirdPredicateRejected.cs` |
| `dynamodb.query-key-condition-ge-negative-n-sort-key-numeric-order` | `4df2823` | ported | `DynamoDb/QueryKeyConditionGeNegativeNSortKeyNumericOrder.cs` |
| `dynamodb.query-key-condition-non-key-missing-partition-begins-with-partition-rejected` | `4df2823` | ported | `DynamoDb/QueryKeyConditionNonKeyMissingPartitionBeginsWithPartitionRejected.cs` |
| `dynamodb.query-key-condition-operand-type-vs-schema-type-rejected` | `4df2823` | ported | `DynamoDb/QueryKeyConditionOperandTypeVsSchemaTypeRejected.cs` |
| `dynamodb.query-key-condition-syntax-error-and-attribute-type-function-rejected` | `4df2823` | ported | `DynamoDb/QueryKeyConditionSyntaxErrorAndAttributeTypeFunctionRejected.cs` |
| `dynamodb.query-key-condition-undefined-value-vs-bad-operand-precedence` | `4df2823` | ported | `DynamoDb/QueryKeyConditionUndefinedValueVsBadOperandPrecedence.cs` |
| `dynamodb.query-key-conditions-comparison-operator-outside-enum-rejected` | `5861b92` | ported | `DynamoDb/QueryKeyConditionsComparisonOperatorOutsideEnumRejected.cs` |
| `dynamodb.query-limit` | `4df2823` | ported | `DynamoDb/QueryLimit.cs` |
| `dynamodb.query-limit-applied-before-filter-expression` | `4df2823` | ported | `DynamoDb/QueryLimitAppliedBeforeFilterExpression.cs` |
| `dynamodb.query-limit-at-partition-count-keeps-lastevaluatedkey-scan-limit-above-count-drops-it` | `4df2823` | ported | `DynamoDb/QueryLimitAtPartitionCountKeepsLastevaluatedkeyScanLimitAboveCountDropsIt.cs` |
| `dynamodb.query-limit-zero-rejected` | `4df2823` | ported | `DynamoDb/QueryLimitZeroRejected.cs` |
| `dynamodb.query-matching-nothing-still-consumes-read-capacity` | `4df2823` | ported | `DynamoDb/QueryMatchingNothingStillConsumesReadCapacity.cs` |
| `dynamodb.query-mixing-key-conditions-and-expression-rejected` | `4df2823` | ported | `DynamoDb/QueryMixingKeyConditionsAndExpressionRejected.cs` |
| `dynamodb.query-natural-1mb-page-truncation` | `4df2823` | ported | `DynamoDb/QueryNatural1mbPageTruncation.cs` |
| `dynamodb.query-negative-limit-rejected` | `abd0811` | ported | `DynamoDb/QueryNegativeLimitRejected.cs` |
| `dynamodb.query-nested-non-redundant-parenthesized-key-condition` | `4df2823` | ported | `DynamoDb/QueryNestedNonRedundantParenthesizedKeyCondition.cs` |
| `dynamodb.query-never-returns-an-empty-page-with-a-last-evaluated-key` | `4df2823` | ported | `DynamoDb/QueryNeverReturnsAnEmptyPageWithALastEvaluatedKey.cs` |
| `dynamodb.query-on-index-consumed-capacity-attributes-the-index` | `4df2823` | ported | `DynamoDb/QueryOnIndexConsumedCapacityAttributesTheIndex.cs` |
| `dynamodb.query-pages-at-1mb-before-a-never-matching-filter` | `4df2823` | ported | `DynamoDb/QueryPagesAt1mbBeforeANeverMatchingFilter.cs` |
| `dynamodb.query-pagination-covers-every-item-exactly-once-in-key-order` | `4df2823` | ported | `DynamoDb/QueryPaginationCoversEveryItemExactlyOnceInKeyOrder.cs` |
| `dynamodb.query-pagination-exclusive-start-key` | `4df2823` | ported | `DynamoDb/QueryPaginationExclusiveStartKey.cs` |
| `dynamodb.query-pagination-no-duplicates` | `4df2823` | ported | `DynamoDb/QueryPaginationNoDuplicates.cs` |
| `dynamodb.query-projection-does-not-widen-the-1mb-page-past-the-items-read` | `763441b` | ported | `DynamoDb/QueryProjectionDoesNotWidenThe1mbPagePastTheItemsRead.cs` |
| `dynamodb.query-reverse-pages-at-1mb-in-descending-key-order` | `4df2823` | ported | `DynamoDb/QueryReversePagesAt1mbInDescendingKeyOrder.cs` |
| `dynamodb.query-scan-exclusive-start-key-empty-value-rejected` | `4df2823` | ported | `DynamoDb/QueryScanExclusiveStartKeyEmptyValueRejected.cs` |
| `dynamodb.query-scan-filterexpression-nested-path-into-unqueried-index-key` | `abd0811` | ported | `DynamoDb/QueryScanFilterexpressionNestedPathIntoUnqueriedIndexKey.cs` |
| `dynamodb.query-scan-index-forward-false` | `4df2823` | ported | `DynamoDb/QueryScanIndexForwardFalse.cs` |
| `dynamodb.query-select-all-attributes-on-partial-projection-gsi-rejected` | `abd0811` | ported | `DynamoDb/QuerySelectAllAttributesOnPartialProjectionGsiRejected.cs` |
| `dynamodb.query-select-count-capacity-matches-full-read-across-multipage-1mb-boundaries-with-mixed-item-sizes` | `abd0811` | ported | `DynamoDb/QuerySelectCountCapacityMatchesFullReadAcrossMultipage1mbBoundariesWithMixedItemSizes.cs` |
| `dynamodb.query-select-count-with-indexes-capacity-under-the-1mb-limit-omits-lastevaluatedkey` | `abd0811` | ported | `DynamoDb/QuerySelectCountWithIndexesCapacityUnderThe1mbLimitOmitsLastevaluatedkey.cs` |
| `dynamodb.query-unbalanced-nested-key-condition-rejected` | `4df2823` | ported | `DynamoDb/QueryUnbalancedNestedKeyConditionRejected.cs` |
| `dynamodb.query-undefined-expression-value-precedes-resource-not-found` | `4df2823` | ported | `DynamoDb/QueryUndefinedExpressionValuePrecedesResourceNotFound.cs` |
| `dynamodb.query-value-first-key-condition-operand-message-states-operator-as-written` | `4df2823` | ported | `DynamoDb/QueryValueFirstKeyConditionOperandMessageStatesOperatorAsWritten.cs` |
| `dynamodb.query-value-first-range-comparison-on-hash-key-wrong-type` | `abd0811` | ported | `DynamoDb/QueryValueFirstRangeComparisonOnHashKeyWrongType.cs` |
| `dynamodb.query-value-first-sort-key-comparison-and-size-of-absent-attribute` | `4df2823` | ported | `DynamoDb/QueryValueFirstSortKeyComparisonAndSizeOfAbsentAttribute.cs` |
| `dynamodb.re-enabling-a-stream-mints-a-new-descriptor` | `4df2823` | ported | `DynamoDb/ReEnablingAStreamMintsANewDescriptor.cs` |
| `dynamodb.recreated-table-does-not-inherit-deleted-tables-gsi-rejected` | `763441b` | ported | `DynamoDb/RecreatedTableDoesNotInheritDeletedTablesGsiRejected.cs` |
| `dynamodb.replica-auto-scaling-describe-update` | `4df2823` | not ported | Application Auto Scaling |
| `dynamodb.replica-autoscaling-not-found` | `4df2823` | ported | `DynamoDb/ReplicaAutoscalingNotFound.cs` |
| `dynamodb.replica-autoscaling-policy-applied` | `4df2823` | not ported | Application Auto Scaling |
| `dynamodb.request-validation-precedes-missing-table-lookup-rejected` | `4df2823` | ported | `DynamoDb/RequestValidationPrecedesMissingTableLookupRejected.cs` |
| `dynamodb.reserved-word-bare-rejected-across-update-filter-and-projection` | `4df2823` | ported | `DynamoDb/ReservedWordBareRejectedAcrossUpdateFilterAndProjection.cs` |
| `dynamodb.reserved-word-needs-expression-attribute-name` | `4df2823` | ported | `DynamoDb/ReservedWordNeedsExpressionAttributeName.cs` |
| `dynamodb.resource-policy-delete-inside-its-update-block-rejected` | `763441b` | ported | `DynamoDb/ResourcePolicyDeleteInsideItsUpdateBlockRejected.cs` |
| `dynamodb.resource-policy-delete-nonexistent-is-noop` | `4df2823` | ported | `DynamoDb/ResourcePolicyDeleteNonexistentIsNoop.cs` |
| `dynamodb.resource-policy-explicit-deny-blocks-access-rejected` | `4df2823` | ported | `DynamoDb/ResourcePolicyExplicitDenyBlocksAccessRejected.cs` |
| `dynamodb.resource-policy-explicit-deny-on-getitem-rejected-put-still-allowed` | `4df2823` | ported | `DynamoDb/ResourcePolicyExplicitDenyOnGetitemRejectedPutStillAllowed.cs` |
| `dynamodb.resource-policy-lifecycle` | `4df2823` | ported | `DynamoDb/ResourcePolicyLifecycle.cs` |
| `dynamodb.resource-policy-not-found` | `4df2823` | ported | `DynamoDb/ResourcePolicyNotFound.cs` |
| `dynamodb.resource-policy-put-get-delete-lifecycle` | `4df2823` | ported | `DynamoDb/ResourcePolicyPutGetDeleteLifecycle.cs` |
| `dynamodb.resource-policy-replaced-inside-its-update-block-rejected` | `763441b` | ported | `DynamoDb/ResourcePolicyReplacedInsideItsUpdateBlockRejected.cs` |
| `dynamodb.resource-policy-revision-mismatch` | `4df2823` | ported | `DynamoDb/ResourcePolicyRevisionMismatch.cs` |
| `dynamodb.response-requestid-format-and-content-length-match-body-on-error` | `4df2823` | ported | `DynamoDb/ResponseRequestidFormatAndContentLengthMatchBodyOnError.cs` |
| `dynamodb.restore-backup-name-conflict` | `4df2823` | ported | `DynamoDb/RestoreBackupNameConflict.cs` |
| `dynamodb.restore-from-backup-drops-tags-stream-ttl-deletion-protection` | `4df2823` | ported | `DynamoDb/RestoreFromBackupDropsTagsStreamTtlDeletionProtection.cs` |
| `dynamodb.restore-from-backup-empty-local-index-override-omits-the-index` | `f50b34c` | ported | `DynamoDb/RestoreFromBackupEmptyLocalIndexOverrideOmitsTheIndex.cs` |
| `dynamodb.restore-from-backup-global-index-override-absent-from-backup-rejected` | `f50b34c` | ported | `DynamoDb/RestoreFromBackupGlobalIndexOverrideAbsentFromBackupRejected.cs` |
| `dynamodb.restore-from-backup-gsi-override-zero-write-capacity-rejected` | `763441b` | ported | `DynamoDb/RestoreFromBackupGsiOverrideZeroWriteCapacityRejected.cs` |
| `dynamodb.restore-from-backup-lifecycle` | `4df2823` | ported | `DynamoDb/RestoreFromBackupLifecycle.cs` |
| `dynamodb.restore-from-backup-not-found-rejected` | `4df2823` | ported | `DynamoDb/RestoreFromBackupNotFoundRejected.cs` |
| `dynamodb.restore-invalid-time` | `4df2823` | ported | `DynamoDb/RestoreInvalidTime.cs` |
| `dynamodb.restore-table-from-backup-creates-active-table` | `4df2823` | ported | `DynamoDb/RestoreTableFromBackupCreatesActiveTable.cs` |
| `dynamodb.restore-table-from-backup-sse-override-uses-customer-key` | `4df2823` | not ported | KMS keys |
| `dynamodb.restore-table-target-name-already-exists-rejected` | `4df2823` | ported | `DynamoDb/RestoreTableTargetNameAlreadyExistsRejected.cs` |
| `dynamodb.restore-table-target-name-conflict-rejected` | `4df2823` | ported | `DynamoDb/RestoreTableTargetNameConflictRejected.cs` |
| `dynamodb.restore-table-to-point-in-time-creates-active-table` | `4df2823` | ported | `DynamoDb/RestoreTableToPointInTimeCreatesActiveTable.cs` |
| `dynamodb.restore-to-earliest-restorable-time-excludes-later-writes` | `4df2823` | ported | `DynamoDb/RestoreToEarliestRestorableTimeExcludesLaterWrites.cs` |
| `dynamodb.restore-to-point-in-time-invalid-restore-time-rejected` | `4df2823` | ported | `DynamoDb/RestoreToPointInTimeInvalidRestoreTimeRejected.cs` |
| `dynamodb.restore-to-point-in-time-invalid-time-rejected` | `4df2823` | ported | `DynamoDb/RestoreToPointInTimeInvalidTimeRejected.cs` |
| `dynamodb.restore-to-point-in-time-lifecycle` | `4df2823` | ported | `DynamoDb/RestoreToPointInTimeLifecycle.cs` |
| `dynamodb.restore-to-point-in-time-target-name-already-exists-rejected` | `abd0811` | ported | `DynamoDb/RestoreToPointInTimeTargetNameAlreadyExistsRejected.cs` |
| `dynamodb.restore-vector-index-override-attribute-name-length-bound` | `763441b` | known gap: EmulatorBudget | `DynamoDb/RestoreVectorIndexOverrideAttributeNameLengthBound.cs` |
| `dynamodb.restored-backup-secondary-indexes-serve-the-backed-up-items` | `763441b` | ported | `DynamoDb/RestoredBackupSecondaryIndexesServeTheBackedUpItems.cs` |
| `dynamodb.return-values-none-condition-denies-all-old-on-condition-check-rejected` | `763441b` | ported | `DynamoDb/ReturnValuesNoneConditionDeniesAllOldOnConditionCheckRejected.cs` |
| `dynamodb.scan-1mb-page-boundary-counts-attribute-name-bytes-not-only-values` | `abd0811` | ported | `DynamoDb/Scan1mbPageBoundaryCountsAttributeNameBytesNotOnlyValues.cs` |
| `dynamodb.scan-1mb-page-boundary-on-a-hash-only-table-with-small-attributes` | `abd0811` | ported | `DynamoDb/Scan1mbPageBoundaryOnAHashOnlyTableWithSmallAttributes.cs` |
| `dynamodb.scan-1mb-page-is-the-minimal-byte-prefix-crossing-the-limit` | `abd0811` | ported | `DynamoDb/Scan1mbPageIsTheMinimalBytePrefixCrossingTheLimit.cs` |
| `dynamodb.scan-all-projected-attributes-rejects-attributes-to-get` | `4df2823` | ported | `DynamoDb/ScanAllProjectedAttributesRejectsAttributesToGet.cs` |
| `dynamodb.scan-and-query-filter-ordering-comparison-on-a-set-attribute-rejected` | `4df2823` | ported | `DynamoDb/ScanAndQueryFilterOrderingComparisonOnASetAttributeRejected.cs` |
| `dynamodb.scan-and-query-filter-set-equality-compares-members-not-order-or-subset` | `4df2823` | ported | `DynamoDb/ScanAndQueryFilterSetEqualityComparesMembersNotOrderOrSubset.cs` |
| `dynamodb.scan-combined-filter-and-projection-does-not-reduce-consumed-capacity` | `4df2823` | ported | `DynamoDb/ScanCombinedFilterAndProjectionDoesNotReduceConsumedCapacity.cs` |
| `dynamodb.scan-conditional-operator-or-unions-legacy-filters` | `4df2823` | ported | `DynamoDb/ScanConditionalOperatorOrUnionsLegacyFilters.cs` |
| `dynamodb.scan-exclusive-start-key-from-another-segment-rejected` | `abd0811` | ported | `DynamoDb/ScanExclusiveStartKeyFromAnotherSegmentRejected.cs` |
| `dynamodb.scan-exclusive-start-key-naming-a-deleted-item-resumes-without-error` | `4df2823` | ported | `DynamoDb/ScanExclusiveStartKeyNamingADeletedItemResumesWithoutError.cs` |
| `dynamodb.scan-exclusive-start-key-naming-an-attribute-outside-the-key-schema-rejected` | `4df2823` | ported | `DynamoDb/ScanExclusiveStartKeyNamingAnAttributeOutsideTheKeySchemaRejected.cs` |
| `dynamodb.scan-filter-attribute-type-matches-collection-and-set-types` | `abd0811` | ported | `DynamoDb/ScanFilterAttributeTypeMatchesCollectionAndSetTypes.cs` |
| `dynamodb.scan-filter-begins-with-non-string-operand-rejected` | `4df2823` | ported | `DynamoDb/ScanFilterBeginsWithNonStringOperandRejected.cs` |
| `dynamodb.scan-filter-begins-with-selects-only-string-values-over-document-types` | `8105249` | ported | `DynamoDb/ScanFilterBeginsWithSelectsOnlyStringValuesOverDocumentTypes.cs` |
| `dynamodb.scan-filter-between-binary-attribute-reversed-bounds-rejected` | `4df2823` | ported | `DynamoDb/ScanFilterBetweenBinaryAttributeReversedBoundsRejected.cs` |
| `dynamodb.scan-filter-between-binary-attribute-unsigned-byte-order-inclusive` | `4df2823` | ported | `DynamoDb/ScanFilterBetweenBinaryAttributeUnsignedByteOrderInclusive.cs` |
| `dynamodb.scan-filter-between-dangling-and-conjunct-rejected` | `abd0811` | ported | `DynamoDb/ScanFilterBetweenDanglingAndConjunctRejected.cs` |
| `dynamodb.scan-filter-between-operator-rejected-for-bs-and-ns-operands` | `abd0811` | ported | `DynamoDb/ScanFilterBetweenOperatorRejectedForBsAndNsOperands.cs` |
| `dynamodb.scan-filter-between-trailing-and-conjunct-precedence` | `abd0811` | ported | `DynamoDb/ScanFilterBetweenTrailingAndConjunctPrecedence.cs` |
| `dynamodb.scan-filter-binary-attribute-unsigned-byte-order` | `4df2823` | ported | `DynamoDb/ScanFilterBinaryAttributeUnsignedByteOrder.cs` |
| `dynamodb.scan-filter-comparison-operator-outside-enum-rejected` | `5861b92` | ported | `DynamoDb/ScanFilterComparisonOperatorOutsideEnumRejected.cs` |
| `dynamodb.scan-filter-conditional-operator-default-matches-and-diverges-from-or` | `abd0811` | ported | `DynamoDb/ScanFilterConditionalOperatorDefaultMatchesAndDivergesFromOr.cs` |
| `dynamodb.scan-filter-conditional-operator-document-value-equality` | `4df2823` | ported | `DynamoDb/ScanFilterConditionalOperatorDocumentValueEquality.cs` |
| `dynamodb.scan-filter-contains-document-typed-operand-rejected` | `abd0811` | ported | `DynamoDb/ScanFilterContainsDocumentTypedOperandRejected.cs` |
| `dynamodb.scan-filter-contains-exact-member-and-size-of-bs-and-ns` | `abd0811` | ported | `DynamoDb/ScanFilterContainsExactMemberAndSizeOfBsAndNs.cs` |
| `dynamodb.scan-filter-contains-operand-type-matrix-legacy-and-expression` | `abd0811` | ported | `DynamoDb/ScanFilterContainsOperandTypeMatrixLegacyAndExpression.cs` |
| `dynamodb.scan-filter-eq-and-contains-type-strict-across-s-n-b` | `4df2823` | ported | `DynamoDb/ScanFilterEqAndContainsTypeStrictAcrossSNB.cs` |
| `dynamodb.scan-filter-expression-between-mixed-type-bounds-rejected` | `abd0811` | ported | `DynamoDb/ScanFilterExpressionBetweenMixedTypeBoundsRejected.cs` |
| `dynamodb.scan-filter-expression-le-and-lt-on-numeric-decimals-and-negatives` | `abd0811` | ported | `DynamoDb/ScanFilterExpressionLeAndLtOnNumericDecimalsAndNegatives.cs` |
| `dynamodb.scan-filter-expression-le-ge-and-binary-begins-with` | `4df2823` | ported | `DynamoDb/ScanFilterExpressionLeGeAndBinaryBeginsWith.cs` |
| `dynamodb.scan-filter-expression-lt-gt-non-orderable-operand-rejected` | `abd0811` | ported | `DynamoDb/ScanFilterExpressionLtGtNonOrderableOperandRejected.cs` |
| `dynamodb.scan-filter-expression-non-distinct-comparator-and-aliased-operands-rejected` | `abd0811` | ported | `DynamoDb/ScanFilterExpressionNonDistinctComparatorAndAliasedOperandsRejected.cs` |
| `dynamodb.scan-filter-expression-non-distinct-function-nested-path-operands-rejected` | `abd0811` | ported | `DynamoDb/ScanFilterExpressionNonDistinctFunctionNestedPathOperandsRejected.cs` |
| `dynamodb.scan-filter-expression-not-and-per-comparison-parens` | `4df2823` | ported | `DynamoDb/ScanFilterExpressionNotAndPerComparisonParens.cs` |
| `dynamodb.scan-filter-expression-ordering-comparison-non-orderable-operand-rejected` | `4df2823` | ported | `DynamoDb/ScanFilterExpressionOrderingComparisonNonOrderableOperandRejected.cs` |
| `dynamodb.scan-filter-expression-redundant-nested-parens-rejected` | `4df2823` | ported | `DynamoDb/ScanFilterExpressionRedundantNestedParensRejected.cs` |
| `dynamodb.scan-filter-in-operator-binary-operand-exact-byte-match` | `abd0811` | ported | `DynamoDb/ScanFilterInOperatorBinaryOperandExactByteMatch.cs` |
| `dynamodb.scan-filter-in-operator-empty-operand-list-rejected` | `abd0811` | ported | `DynamoDb/ScanFilterInOperatorEmptyOperandListRejected.cs` |
| `dynamodb.scan-filter-le-lt-ge-binary-attribute-and-legacy-between-unsigned-byte-order` | `abd0811` | ported | `DynamoDb/ScanFilterLeLtGeBinaryAttributeAndLegacyBetweenUnsignedByteOrder.cs` |
| `dynamodb.scan-filter-legacy-between-binary-attribute-reversed-bounds-rejected` | `abd0811` | ported | `DynamoDb/ScanFilterLegacyBetweenBinaryAttributeReversedBoundsRejected.cs` |
| `dynamodb.scan-filter-legacy-contains-set-typed-operand-rejected` | `abd0811` | ported | `DynamoDb/ScanFilterLegacyContainsSetTypedOperandRejected.cs` |
| `dynamodb.scan-filter-legacy-contains-wrong-operand-count-rejected` | `4df2823` | ported | `DynamoDb/ScanFilterLegacyContainsWrongOperandCountRejected.cs` |
| `dynamodb.scan-filter-legacy-in-string-and-numeric` | `4df2823` | ported | `DynamoDb/ScanFilterLegacyInStringAndNumeric.cs` |
| `dynamodb.scan-filter-legacy-in-with-a-large-operand-list` | `4df2823` | ported | `DynamoDb/ScanFilterLegacyInWithALargeOperandList.cs` |
| `dynamodb.scan-filter-legacy-non-equality-comparator-rejected-on-set-types` | `abd0811` | ported | `DynamoDb/ScanFilterLegacyNonEqualityComparatorRejectedOnSetTypes.cs` |
| `dynamodb.scan-filter-legacy-numeric-decimal-negative` | `4df2823` | ported | `DynamoDb/ScanFilterLegacyNumericDecimalNegative.cs` |
| `dynamodb.scan-filter-legacy-set-equality-eq-ne-on-ss-ns-bs` | `abd0811` | ported | `DynamoDb/ScanFilterLegacySetEqualityEqNeOnSsNsBs.cs` |
| `dynamodb.scan-filter-legacy-string-byte-order` | `4df2823` | ported | `DynamoDb/ScanFilterLegacyStringByteOrder.cs` |
| `dynamodb.scan-filter-list-index-paths-under-or-and-attribute-type-on-nested-paths` | `abd0811` | ported | `DynamoDb/ScanFilterListIndexPathsUnderOrAndAttributeTypeOnNestedPaths.cs` |
| `dynamodb.scan-filter-map-key-over-65535-characters-rejected` | `5861b92` | ported | `DynamoDb/ScanFilterMapKeyOver65535CharactersRejected.cs` |
| `dynamodb.scan-filter-ne-and-not-contains-on-missing-attribute` | `4df2823` | ported | `DynamoDb/ScanFilterNeAndNotContainsOnMissingAttribute.cs` |
| `dynamodb.scan-filter-nested-document-path-forms` | `abd0811` | ported | `DynamoDb/ScanFilterNestedDocumentPathForms.cs` |
| `dynamodb.scan-filter-not-contains-operand-type-matrix-legacy-and-expression` | `abd0811` | ported | `DynamoDb/ScanFilterNotContainsOperandTypeMatrixLegacyAndExpression.cs` |
| `dynamodb.scan-filter-not-equal-type-strict-across-s-n-b` | `abd0811` | ported | `DynamoDb/ScanFilterNotEqualTypeStrictAcrossSNB.cs` |
| `dynamodb.scan-filter-ordering-comparators-reject-list-and-map-operands` | `abd0811` | ported | `DynamoDb/ScanFilterOrderingComparatorsRejectListAndMapOperands.cs` |
| `dynamodb.scan-filter-size-counts-utf16-code-units-not-bytes` | `abd0811` | ported | `DynamoDb/ScanFilterSizeCountsUtf16CodeUnitsNotBytes.cs` |
| `dynamodb.scan-filter-size-covers-s-b-ss-l-m-not-n` | `4df2823` | ported | `DynamoDb/ScanFilterSizeCoversSBSsLMNotN.cs` |
| `dynamodb.scan-filter-size-function-name-is-case-sensitive` | `abd0811` | ported | `DynamoDb/ScanFilterSizeFunctionNameIsCaseSensitive.cs` |
| `dynamodb.scan-filterexpression-key-path-through-function-or-alias-rejected` | `abd0811` | ported | `DynamoDb/ScanFilterexpressionKeyPathThroughFunctionOrAliasRejected.cs` |
| `dynamodb.scan-gsi-include-projection-unprojected-attribute-rejected-base-table-contrast` | `abd0811` | ported | `DynamoDb/ScanGsiIncludeProjectionUnprojectedAttributeRejectedBaseTableContrast.cs` |
| `dynamodb.scan-gsi-named-without-its-base-table-rejected` | `763441b` | ported | `DynamoDb/ScanGsiNamedWithoutItsBaseTableRejected.cs` |
| `dynamodb.scan-index-arn-as-table-name-rejected` | `763441b` | ported | `DynamoDb/ScanIndexArnAsTableNameRejected.cs` |
| `dynamodb.scan-index-outside-its-base-table-rejected` | `763441b` | ported | `DynamoDb/ScanIndexOutsideItsBaseTableRejected.cs` |
| `dynamodb.scan-keys-only-lsi-serves-index-data-and-fetches-unprojected-attributes` | `763441b` | ported | `DynamoDb/ScanKeysOnlyLsiServesIndexDataAndFetchesUnprojectedAttributes.cs` |
| `dynamodb.scan-pages-at-1mb-with-and-without-never-matching-filter` | `4df2823` | ported | `DynamoDb/ScanPagesAt1mbWithAndWithoutNeverMatchingFilter.cs` |
| `dynamodb.scan-pagination-exclusive-start-key` | `4df2823` | ported | `DynamoDb/ScanPaginationExclusiveStartKey.cs` |
| `dynamodb.scan-parallel-segments` | `4df2823` | ported | `DynamoDb/ScanParallelSegments.cs` |
| `dynamodb.scan-query-conditional-operator-needs-two-filter-conditions-rejected` | `4df2823` | ported | `DynamoDb/ScanQueryConditionalOperatorNeedsTwoFilterConditionsRejected.cs` |
| `dynamodb.scan-query-legacy-and-expression-mixing-names-every-parameter-rejected` | `4df2823` | ported | `DynamoDb/ScanQueryLegacyAndExpressionMixingNamesEveryParameterRejected.cs` |
| `dynamodb.scan-return-consumed-capacity-invalid-enum-rejected` | `abd0811` | ported | `DynamoDb/ScanReturnConsumedCapacityInvalidEnumRejected.cs` |
| `dynamodb.scan-returns-all-items` | `4df2823` | ported | `DynamoDb/ScanReturnsAllItems.cs` |
| `dynamodb.scan-select-all-attributes-on-partial-projection-index-rejected` | `4df2823` | ported | `DynamoDb/ScanSelectAllAttributesOnPartialProjectionIndexRejected.cs` |
| `dynamodb.scan-totalsegments-above-the-model-maximum-rejected` | `abd0811` | ported | `DynamoDb/ScanTotalsegmentsAboveTheModelMaximumRejected.cs` |
| `dynamodb.scan-with-filter` | `4df2823` | ported | `DynamoDb/ScanWithFilter.cs` |
| `dynamodb.sdk-retry-replays-the-wire-and-only-the-token-stops-the-duplicate` | `4df2823` | ported | `DynamoDb/SdkRetryReplaysTheWireAndOnlyTheTokenStopsTheDuplicate.cs` |
| `dynamodb.search-vectors-between-reversed-bounds-rejected` | `8105249` | ported | `DynamoDb/SearchVectorsBetweenReversedBoundsRejected.cs` |
| `dynamodb.search-vectors-consumed-capacity-is-vector-bytes-only-floored-and-scales` | `4df2823` | ported | `DynamoDb/SearchVectorsConsumedCapacityIsVectorBytesOnlyFlooredAndScales.cs` |
| `dynamodb.search-vectors-dimension-mismatch-rejected` | `4df2823` | ported | `DynamoDb/SearchVectorsDimensionMismatchRejected.cs` |
| `dynamodb.search-vectors-dot-product-order-and-score-precision` | `4df2823` | ported | `DynamoDb/SearchVectorsDotProductOrderAndScorePrecision.cs` |
| `dynamodb.search-vectors-dot-product-score-rounds-integer-above-2-24-to-float32` | `abd0811` | ported | `DynamoDb/SearchVectorsDotProductScoreRoundsIntegerAbove224ToFloat32.cs` |
| `dynamodb.search-vectors-expression-attribute-name-mismatch-rejected` | `abd0811` | ported | `DynamoDb/SearchVectorsExpressionAttributeNameMismatchRejected.cs` |
| `dynamodb.search-vectors-expression-attribute-value-mismatch-rejected` | `4df2823` | ported | `DynamoDb/SearchVectorsExpressionAttributeValueMismatchRejected.cs` |
| `dynamodb.search-vectors-in-list-of-101-values-rejected` | `8105249` | ported | `DynamoDb/SearchVectorsInListOf101ValuesRejected.cs` |
| `dynamodb.search-vectors-inline-filter-boolean-combinations-under-partition-key` | `8105249` | ported | `DynamoDb/SearchVectorsInlineFilterBooleanCombinationsUnderPartitionKey.cs` |
| `dynamodb.search-vectors-inline-filter-missing-attribute-matches-inequality-and-not` | `8105249` | ported | `DynamoDb/SearchVectorsInlineFilterMissingAttributeMatchesInequalityAndNot.cs` |
| `dynamodb.search-vectors-inline-filter-operators-select-the-documented-items` | `8105249` | ported | `DynamoDb/SearchVectorsInlineFilterOperatorsSelectTheDocumentedItems.cs` |
| `dynamodb.search-vectors-map-element-rejected-as-non-number-at-any-key-length` | `5861b92` | ported | `DynamoDb/SearchVectorsMapElementRejectedAsNonNumberAtAnyKeyLength.cs` |
| `dynamodb.search-vectors-non-numeric-search-vector-element-rejected` | `4df2823` | ported | `DynamoDb/SearchVectorsNonNumericSearchVectorElementRejected.cs` |
| `dynamodb.search-vectors-not-found` | `4df2823` | ported | `DynamoDb/SearchVectorsNotFound.cs` |
| `dynamodb.search-vectors-number-inline-filter-range-and-between-inclusive` | `8105249` | ported | `DynamoDb/SearchVectorsNumberInlineFilterRangeAndBetweenInclusive.cs` |
| `dynamodb.search-vectors-orders-by-cosine-distance` | `4df2823` | ported | `DynamoDb/SearchVectorsOrdersByCosineDistance.cs` |
| `dynamodb.search-vectors-partition-key-condition-outside-top-level-equality-rejected` | `8105249` | ported | `DynamoDb/SearchVectorsPartitionKeyConditionOutsideTopLevelEqualityRejected.cs` |
| `dynamodb.search-vectors-query-workflow` | `4df2823` | ported | `DynamoDb/SearchVectorsQueryWorkflow.cs` |
| `dynamodb.search-vectors-range-operators-number-inline-filter-only` | `8105249` | ported | `DynamoDb/SearchVectorsRangeOperatorsNumberInlineFilterOnly.cs` |
| `dynamodb.search-vectors-resource-not-found-rejected` | `4df2823` | ported | `DynamoDb/SearchVectorsResourceNotFoundRejected.cs` |
| `dynamodb.search-vectors-unknown-index-rejected` | `4df2823` | ported | `DynamoDb/SearchVectorsUnknownIndexRejected.cs` |
| `dynamodb.second-put-resource-policy-inside-update-window-rejected` | `763441b` | ported | `DynamoDb/SecondPutResourcePolicyInsideUpdateWindowRejected.cs` |
| `dynamodb.second-restore-onto-a-target-a-restore-is-creating-rejected` | `8105249` | ported | `DynamoDb/SecondRestoreOntoATargetARestoreIsCreatingRejected.cs` |
| `dynamodb.select-all-projected-attributes-requires-an-index-rejected` | `4df2823` | ported | `DynamoDb/SelectAllProjectedAttributesRequiresAnIndexRejected.cs` |
| `dynamodb.select-non-specific-values-reject-projection-expression` | `4df2823` | ported | `DynamoDb/SelectNonSpecificValuesRejectProjectionExpression.cs` |
| `dynamodb.server-side-point-in-time-recovery-enforced-after-enable` | `4df2823` | ported | `DynamoDb/ServerSidePointInTimeRecoveryEnforcedAfterEnable.cs` |
| `dynamodb.set-arithmetic-grouping-size-utf16-and-add-empty-string-to-set` | `4df2823` | ported | `DynamoDb/SetArithmeticGroupingSizeUtf16AndAddEmptyStringToSet.cs` |
| `dynamodb.set-arithmetic-missing-operand-on-absent-item-rejected` | `abd0811` | ported | `DynamoDb/SetArithmeticMissingOperandOnAbsentItemRejected.cs` |
| `dynamodb.set-arithmetic-on-missing-attribute-rejected` | `4df2823` | ported | `DynamoDb/SetArithmeticOnMissingAttributeRejected.cs` |
| `dynamodb.set-arithmetic-on-stored-binary-set-rejected` | `5861b92` | ported | `DynamoDb/SetArithmeticOnStoredBinarySetRejected.cs` |
| `dynamodb.sets-reject-empty-and-duplicate-members` | `4df2823` | ported | `DynamoDb/SetsRejectEmptyAndDuplicateMembers.cs` |
| `dynamodb.sigv4-auth-missing-forms-give-missing-authentication-token` | `4df2823` | known gap: DynamoDbAuthentication | `DynamoDb/Sigv4AuthMissingFormsGiveMissingAuthenticationToken.cs` |
| `dynamodb.sigv4-non-aws4-header-and-query-missing-signedheaders-rejected` | `abd0811` | known gap: DynamoDbAuthentication | `DynamoDb/Sigv4NonAws4HeaderAndQueryMissingSignedheadersRejected.cs` |
| `dynamodb.sigv4-query-string-presigned-list-tables-accepted` | `4df2823` | ported | `DynamoDb/Sigv4QueryStringPresignedListTablesAccepted.cs` |
| `dynamodb.sigv4-query-string-presigned-list-tables-tampered-signature-rejected` | `4df2823` | known gap: DynamoDbAuthentication | `DynamoDb/Sigv4QueryStringPresignedListTablesTamperedSignatureRejected.cs` |
| `dynamodb.sse-with-a-kms-alias-reports-the-resolved-key-arn` | `4df2823` | not ported | KMS keys |
| `dynamodb.stale-condition-update-rejected-leaves-counter-and-audit-trail-intact` | `4df2823` | ported | `DynamoDb/StaleConditionUpdateRejectedLeavesCounterAndAuditTrailIntact.cs` |
| `dynamodb.start-bulk-put-items-input-without-bucket-or-format-rejected` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.start-bulk-put-items-while-a-load-runs-on-the-table-rejected` | `8105249` | not ported | S3 (exports and imports) |
| `dynamodb.start-bulk-put-items-without-tier-runs-standard` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb.stream-arn-tag-list-untag-independent-of-table` | `4df2823` | ported | `DynamoDb/StreamArnTagListUntagIndependentOfTable.cs` |
| `dynamodb.stream-iterator-at-and-after-sequence-number-resume-exactly` | `4df2823` | ported | `DynamoDb/StreamIteratorAtAndAfterSequenceNumberResumeExactly.cs` |
| `dynamodb.stream-records-iterator-and-images` | `4df2823` | ported | `DynamoDb/StreamRecordsIteratorAndImages.cs` |
| `dynamodb.stream-small-limit-walk-sees-every-record-once-and-unknown-shard-not-found` | `4df2823` | ported | `DynamoDb/StreamSmallLimitWalkSeesEveryRecordOnceAndUnknownShardNotFound.cs` |
| `dynamodb.stream-view-type-cannot-be-changed-in-place` | `4df2823` | ported | `DynamoDb/StreamViewTypeCannotBeChangedInPlace.cs` |
| `dynamodb.string-revision-token-conditional-writes-refuse-stale-and-unissued-tokens` | `4df2823` | ported | `DynamoDb/StringRevisionTokenConditionalWritesRefuseStaleAndUnissuedTokens.cs` |
| `dynamodb.string-sort-key-ascii-byte-order-in-ranges-prefixes-and-paging` | `4df2823` | ported | `DynamoDb/StringSortKeyAsciiByteOrderInRangesPrefixesAndPaging.cs` |
| `dynamodb.string-sort-key-orders-by-utf8-bytes` | `4df2823` | ported | `DynamoDb/StringSortKeyOrdersByUtf8Bytes.cs` |
| `dynamodb.strongly-consistent-reads-miss-an-item-once-delete-item-returns` | `763441b` | ported | `DynamoDb/StronglyConsistentReadsMissAnItemOnceDeleteItemReturns.cs` |
| `dynamodb.table-arn-accepted-wherever-table-name-is` | `4df2823` | ported | `DynamoDb/TableArnAcceptedWhereverTableNameIs.cs` |
| `dynamodb.table-arn-addresses-a-table-wherever-a-name-does` | `4df2823` | ported | `DynamoDb/TableArnAddressesATableWhereverANameDoes.cs` |
| `dynamodb.table-class-round-trips-and-applies-to-indexes` | `4df2823` | ported | `DynamoDb/TableClassRoundTripsAndAppliesToIndexes.cs` |
| `dynamodb.table-class-update-limit-exceeded-rejected` | `4df2823` | ported | `DynamoDb/TableClassUpdateLimitExceededRejected.cs` |
| `dynamodb.table-name-charset-and-length-validated-before-existence-rejected` | `4df2823` | ported | `DynamoDb/TableNameCharsetAndLengthValidatedBeforeExistenceRejected.cs` |
| `dynamodb.table-name-is-scoped-to-its-region` | `4df2823` | ported | `DynamoDb/TableNameIsScopedToItsRegion.cs` |
| `dynamodb.table-name-validation-precedes-existence-on-data-plane` | `4df2823` | ported | `DynamoDb/TableNameValidationPrecedesExistenceOnDataPlane.cs` |
| `dynamodb.table-policy-deny-on-table-arn-leaves-index-query-served-rejected` | `8105249` | ported | `DynamoDb/TablePolicyDenyOnTableArnLeavesIndexQueryServedRejected.cs` |
| `dynamodb.table-recreated-under-a-deleted-name-starts-with-no-items` | `763441b` | ported | `DynamoDb/TableRecreatedUnderADeletedNameStartsWithNoItems.cs` |
| `dynamodb.table-replica-auto-scaling-update-reflected` | `4df2823` | not ported | Application Auto Scaling |
| `dynamodb.table-with-sort-key` | `4df2823` | ported | `DynamoDb/TableWithSortKey.cs` |
| `dynamodb.tag-overwrite-absent-untag-and-recreated-table-starts-untagged` | `4df2823` | ported | `DynamoDb/TagOverwriteAbsentUntagAndRecreatedTableStartsUntagged.cs` |
| `dynamodb.tag-resource-aws-prefixed-key-rejected-and-its-companion-key-not-applied` | `abd0811` | ported | `DynamoDb/TagResourceAwsPrefixedKeyRejectedAndItsCompanionKeyNotApplied.cs` |
| `dynamodb.tag-resource-exceeds-tag-limit-rejected` | `4df2823` | ported | `DynamoDb/TagResourceExceedsTagLimitRejected.cs` |
| `dynamodb.tag-resource-nonexistent-stream-arn-rejected` | `4df2823` | ported | `DynamoDb/TagResourceNonexistentStreamArnRejected.cs` |
| `dynamodb.tag-resource-second-call-adds-keys-and-retagging-replaces-the-value` | `abd0811` | ported | `DynamoDb/TagResourceSecondCallAddsKeysAndRetaggingReplacesTheValue.cs` |
| `dynamodb.transact-condition-check-begins-with-binary-set-operand-rejected` | `8105249` | ported | `DynamoDb/TransactConditionCheckBeginsWithBinarySetOperandRejected.cs` |
| `dynamodb.transact-condition-check-begins-with-map-prefix-rejected` | `8105249` | ported | `DynamoDb/TransactConditionCheckBeginsWithMapPrefixRejected.cs` |
| `dynamodb.transact-condition-check-in-over-string-set-matches-by-set-equality` | `f50b34c` | ported | `DynamoDb/TransactConditionCheckInOverStringSetMatchesBySetEquality.cs` |
| `dynamodb.transact-condition-check-name-substitute-length-bounds-rejected` | `5861b92` | ported | `DynamoDb/TransactConditionCheckNameSubstituteLengthBoundsRejected.cs` |
| `dynamodb.transact-condition-check-on-a-just-deleted-item-rejected` | `763441b` | ported | `DynamoDb/TransactConditionCheckOnAJustDeletedItemRejected.cs` |
| `dynamodb.transact-condition-check-on-absent-item-passes-without-creating-it` | `4df2823` | ported | `DynamoDb/TransactConditionCheckOnAbsentItemPassesWithoutCreatingIt.cs` |
| `dynamodb.transact-condition-check-ordering-comparator-on-list-attribute-rejected` | `f50b34c` | ported | `DynamoDb/TransactConditionCheckOrderingComparatorOnListAttributeRejected.cs` |
| `dynamodb.transact-condition-check-unknown-attribute-type-name-rejected` | `abd0811` | ported | `DynamoDb/TransactConditionCheckUnknownAttributeTypeNameRejected.cs` |
| `dynamodb.transact-delete-expression-attribute-name-over-65535-chars-rejected` | `5861b92` | ported | `DynamoDb/TransactDeleteExpressionAttributeNameOver65535CharsRejected.cs` |
| `dynamodb.transact-delete-unknown-return-values-on-condition-check-failure-rejected` | `5861b92` | ported | `DynamoDb/TransactDeleteUnknownReturnValuesOnConditionCheckFailureRejected.cs` |
| `dynamodb.transact-get-and-write-items-table-arn-naming-another-region-rejected` | `4df2823` | ported | `DynamoDb/TransactGetAndWriteItemsTableArnNamingAnotherRegionRejected.cs` |
| `dynamodb.transact-get-items` | `4df2823` | ported | `DynamoDb/TransactGetItems.cs` |
| `dynamodb.transact-get-items-aggregate-size-over-4mb-rejected` | `4df2823` | ported | `DynamoDb/TransactGetItemsAggregateSizeOver4mbRejected.cs` |
| `dynamodb.transact-get-items-at-the-100-item-cap-across-two-tables` | `4df2823` | ported | `DynamoDb/TransactGetItemsAtThe100ItemCapAcrossTwoTables.cs` |
| `dynamodb.transact-get-items-attribute-name-value-length-bounds-rejected` | `5861b92` | ported | `DynamoDb/TransactGetItemsAttributeNameValueLengthBoundsRejected.cs` |
| `dynamodb.transact-get-items-bills-missing-items-and-reports-indexes-capacity` | `4df2823` | ported | `DynamoDb/TransactGetItemsBillsMissingItemsAndReportsIndexesCapacity.cs` |
| `dynamodb.transact-get-items-consumes-twice-a-strongly-consistent-read` | `4df2823` | ported | `DynamoDb/TransactGetItemsConsumesTwiceAStronglyConsistentRead.cs` |
| `dynamodb.transact-get-items-empty-list-rejected-hundred-served-in-order` | `5861b92` | ported | `DynamoDb/TransactGetItemsEmptyListRejectedHundredServedInOrder.cs` |
| `dynamodb.transact-get-items-meeting-an-in-flight-write-rejected` | `8105249` | known gap: DynamoDbTransactionConflicts | `DynamoDb/TransactGetItemsMeetingAnInFlightWriteRejected.cs` |
| `dynamodb.transact-get-items-multi-table` | `4df2823` | ported | `DynamoDb/TransactGetItemsMultiTable.cs` |
| `dynamodb.transact-get-items-never-observes-a-torn-transfer` | `4df2823` | ported | `DynamoDb/TransactGetItemsNeverObservesATornTransfer.cs` |
| `dynamodb.transact-get-items-over-the-item-cap-rejected` | `4df2823` | ported | `DynamoDb/TransactGetItemsOverTheItemCapRejected.cs` |
| `dynamodb.transact-get-items-preserves-request-order` | `4df2823` | ported | `DynamoDb/TransactGetItemsPreservesRequestOrder.cs` |
| `dynamodb.transact-get-items-reports-capacity-per-table-as-a-list` | `4df2823` | ported | `DynamoDb/TransactGetItemsReportsCapacityPerTableAsAList.cs` |
| `dynamodb.transact-get-items-table-name-outside-length-bounds-rejected` | `5861b92` | ported | `DynamoDb/TransactGetItemsTableNameOutsideLengthBoundsRejected.cs` |
| `dynamodb.transact-get-items-top-level-vs-cancellation-error-class` | `4df2823` | ported | `DynamoDb/TransactGetItemsTopLevelVsCancellationErrorClass.cs` |
| `dynamodb.transact-items-accept-placeholders-without-an-expression` | `4df2823` | ported | `DynamoDb/TransactItemsAcceptPlaceholdersWithoutAnExpression.cs` |
| `dynamodb.transact-oversized-hash-key-cancels-with-validation-error` | `4df2823` | ported | `DynamoDb/TransactOversizedHashKeyCancelsWithValidationError.cs` |
| `dynamodb.transact-put-condition-value-map-key-length-bound-rejected` | `5861b92` | ported | `DynamoDb/TransactPutConditionValueMapKeyLengthBoundRejected.cs` |
| `dynamodb.transact-put-map-key-over-65535-chars-rejected` | `5861b92` | ported | `DynamoDb/TransactPutMapKeyOver65535CharsRejected.cs` |
| `dynamodb.transact-put-return-values-on-condition-failure-outside-enum-rejected` | `5861b92` | ported | `DynamoDb/TransactPutReturnValuesOnConditionFailureOutsideEnumRejected.cs` |
| `dynamodb.transact-token-replay-consumed-capacity-is-a-read-not-a-write` | `4df2823` | ported | `DynamoDb/TransactTokenReplayConsumedCapacityIsAReadNotAWrite.cs` |
| `dynamodb.transact-unused-expression-attribute-name-on-condition-check-and-get-rejected` | `4df2823` | ported | `DynamoDb/TransactUnusedExpressionAttributeNameOnConditionCheckAndGetRejected.cs` |
| `dynamodb.transact-update-add-number-set-onto-stored-number-set-unions` | `f50b34c` | ported | `DynamoDb/TransactUpdateAddNumberSetOntoStoredNumberSetUnions.cs` |
| `dynamodb.transact-update-add-onto-stored-map-cancels-rejected` | `f50b34c` | ported | `DynamoDb/TransactUpdateAddOntoStoredMapCancelsRejected.cs` |
| `dynamodb.transact-update-bare-guard-shapes-on-absent-key-cancel` | `abd0811` | ported | `DynamoDb/TransactUpdateBareGuardShapesOnAbsentKeyCancel.cs` |
| `dynamodb.transact-update-condition-needs-item-cancels-the-passing-sibling` | `4df2823` | ported | `DynamoDb/TransactUpdateConditionNeedsItemCancelsThePassingSibling.cs` |
| `dynamodb.transact-update-if-not-exists-seeds-counter-and-list-on-absent-item` | `abd0811` | ported | `DynamoDb/TransactUpdateIfNotExistsSeedsCounterAndListOnAbsentItem.cs` |
| `dynamodb.transact-update-operand-type-mismatch-with-stored-value-cancels-rejected` | `abd0811` | ported | `DynamoDb/TransactUpdateOperandTypeMismatchWithStoredValueCancelsRejected.cs` |
| `dynamodb.transact-update-path-invalid-for-stored-item-cancels-rejected` | `abd0811` | ported | `DynamoDb/TransactUpdatePathInvalidForStoredItemCancelsRejected.cs` |
| `dynamodb.transact-update-remove-list-index-on-stored-null-cancels-rejected` | `f50b34c` | ported | `DynamoDb/TransactUpdateRemoveListIndexOnStoredNullCancelsRejected.cs` |
| `dynamodb.transact-update-return-values-on-condition-failure-outside-enum-rejected` | `5861b92` | ported | `DynamoDb/TransactUpdateReturnValuesOnConditionFailureOutsideEnumRejected.cs` |
| `dynamodb.transact-update-set-arithmetic-on-stored-binary-cancels-rejected` | `f50b34c` | ported | `DynamoDb/TransactUpdateSetArithmeticOnStoredBinaryCancelsRejected.cs` |
| `dynamodb.transact-write-aggregate-size-over-4mb-rejected` | `4df2823` | ported | `DynamoDb/TransactWriteAggregateSizeOver4mbRejected.cs` |
| `dynamodb.transact-write-all-or-nothing` | `4df2823` | ported | `DynamoDb/TransactWriteAllOrNothing.cs` |
| `dynamodb.transact-write-cancellation-omits-capacity-and-collection-metrics` | `abd0811` | ported | `DynamoDb/TransactWriteCancellationOmitsCapacityAndCollectionMetrics.cs` |
| `dynamodb.transact-write-condition-check-and-conditional-put-billing` | `4df2823` | ported | `DynamoDb/TransactWriteConditionCheckAndConditionalPutBilling.cs` |
| `dynamodb.transact-write-condition-check-begins-with-string-set-operand-rejected` | `8105249` | ported | `DynamoDb/TransactWriteConditionCheckBeginsWithStringSetOperandRejected.cs` |
| `dynamodb.transact-write-condition-check-failure-returns-item-rejected` | `4df2823` | ported | `DynamoDb/TransactWriteConditionCheckFailureReturnsItemRejected.cs` |
| `dynamodb.transact-write-condition-check-unknown-return-values-rejected` | `5861b92` | ported | `DynamoDb/TransactWriteConditionCheckUnknownReturnValuesRejected.cs` |
| `dynamodb.transact-write-condition-failure-gzip-answer-carries-every-stored-item-rejected` | `8105249` | ported | `DynamoDb/TransactWriteConditionFailureGzipAnswerCarriesEveryStoredItemRejected.cs` |
| `dynamodb.transact-write-condition-function-type-mismatch-and-list-exact-match` | `abd0811` | ported | `DynamoDb/TransactWriteConditionFunctionTypeMismatchAndListExactMatch.cs` |
| `dynamodb.transact-write-condition-non-orderable-literal-rejected` | `4df2823` | ported | `DynamoDb/TransactWriteConditionNonOrderableLiteralRejected.cs` |
| `dynamodb.transact-write-conflict-reason-is-transaction-conflict` | `4df2823` | ported | `DynamoDb/TransactWriteConflictReasonIsTransactionConflict.cs` |
| `dynamodb.transact-write-delete-condition-failure-cancels-transaction` | `4df2823` | ported | `DynamoDb/TransactWriteDeleteConditionFailureCancelsTransaction.cs` |
| `dynamodb.transact-write-exceeds-100-items` | `4df2823` | ported | `DynamoDb/TransactWriteExceeds100Items.cs` |
| `dynamodb.transact-write-expression-parse-errors-rejected-top-level` | `4df2823` | ported | `DynamoDb/TransactWriteExpressionParseErrorsRejectedTopLevel.cs` |
| `dynamodb.transact-write-four-simultaneous-failures-all-old-items-rejected` | `abd0811` | ported | `DynamoDb/TransactWriteFourSimultaneousFailuresAllOldItemsRejected.cs` |
| `dynamodb.transact-write-idempotency-mismatch` | `4df2823` | ported | `DynamoDb/TransactWriteIdempotencyMismatch.cs` |
| `dynamodb.transact-write-idempotency-token` | `4df2823` | ported | `DynamoDb/TransactWriteIdempotencyToken.cs` |
| `dynamodb.transact-write-items-action-cap-outranks-a-missing-table` | `f50b34c` | ported | `DynamoDb/TransactWriteItemsActionCapOutranksAMissingTable.cs` |
| `dynamodb.transact-write-items-action-cap-outranks-an-oversized-item-rejected` | `8105249` | ported | `DynamoDb/TransactWriteItemsActionCapOutranksAnOversizedItemRejected.cs` |
| `dynamodb.transact-write-items-action-cap-outranks-two-actions-on-one-item-rejected` | `8105249` | ported | `DynamoDb/TransactWriteItemsActionCapOutranksTwoActionsOnOneItemRejected.cs` |
| `dynamodb.transact-write-items-attribute-type-bs-on-binary-cancels-the-transaction` | `8105249` | ported | `DynamoDb/TransactWriteItemsAttributeTypeBsOnBinaryCancelsTheTransaction.cs` |
| `dynamodb.transact-write-items-begins-with-number-set-operand-rejected` | `8105249` | ported | `DynamoDb/TransactWriteItemsBeginsWithNumberSetOperandRejected.cs` |
| `dynamodb.transact-write-items-cancelled-by-condition-failure-reports-no-consumed-capacity` | `4df2823` | ported | `DynamoDb/TransactWriteItemsCancelledByConditionFailureReportsNoConsumedCapacity.cs` |
| `dynamodb.transact-write-items-client-token-idempotent-mismatch-rejected` | `4df2823` | ported | `DynamoDb/TransactWriteItemsClientTokenIdempotentMismatchRejected.cs` |
| `dynamodb.transact-write-items-collection-metrics-name-each-written-lsi-collection` | `f50b34c` | ported | `DynamoDb/TransactWriteItemsCollectionMetricsNameEachWrittenLsiCollection.cs` |
| `dynamodb.transact-write-items-condition-check-contains-set-cancels-with-all-old-item` | `abd0811` | ported | `DynamoDb/TransactWriteItemsConditionCheckContainsSetCancelsWithAllOldItem.cs` |
| `dynamodb.transact-write-items-condition-check-in-with-101-operands-rejected` | `f50b34c` | ported | `DynamoDb/TransactWriteItemsConditionCheckInWith101OperandsRejected.cs` |
| `dynamodb.transact-write-items-condition-check-list-index-and-nested-path-cancels` | `abd0811` | ported | `DynamoDb/TransactWriteItemsConditionCheckListIndexAndNestedPathCancels.cs` |
| `dynamodb.transact-write-items-condition-checks-count-toward-the-action-cap-rejected` | `f50b34c` | ported | `DynamoDb/TransactWriteItemsConditionChecksCountTowardTheActionCapRejected.cs` |
| `dynamodb.transact-write-items-condition-evaluated-before-update-runtime-validation` | `abd0811` | ported | `DynamoDb/TransactWriteItemsConditionEvaluatedBeforeUpdateRuntimeValidation.cs` |
| `dynamodb.transact-write-items-condition-expression-defects-match-putitem-message` | `4df2823` | ported | `DynamoDb/TransactWriteItemsConditionExpressionDefectsMatchPutitemMessage.cs` |
| `dynamodb.transact-write-items-consumes-twice-a-plain-write` | `4df2823` | ported | `DynamoDb/TransactWriteItemsConsumesTwiceAPlainWrite.cs` |
| `dynamodb.transact-write-items-delete-of-absent-item-is-a-no-op-that-still-commits` | `abd0811` | ported | `DynamoDb/TransactWriteItemsDeleteOfAbsentItemIsANoOpThatStillCommits.cs` |
| `dynamodb.transact-write-items-delete-operand-type-and-condition-check-reasons-track-item-identity` | `abd0811` | ported | `DynamoDb/TransactWriteItemsDeleteOperandTypeAndConditionCheckReasonsTrackItemIdentity.cs` |
| `dynamodb.transact-write-items-delete-with-failed-condition-cancels-other-deletes-too` | `4df2823` | ported | `DynamoDb/TransactWriteItemsDeleteWithFailedConditionCancelsOtherDeletesToo.cs` |
| `dynamodb.transact-write-items-duplicate-key-rejected` | `4df2823` | ported | `DynamoDb/TransactWriteItemsDuplicateKeyRejected.cs` |
| `dynamodb.transact-write-items-empty-index-key-validates-not-cancels` | `4df2823` | ported | `DynamoDb/TransactWriteItemsEmptyIndexKeyValidatesNotCancels.cs` |
| `dynamodb.transact-write-items-expression-size-limit-applies-per-action` | `4df2823` | ported | `DynamoDb/TransactWriteItemsExpressionSizeLimitAppliesPerAction.cs` |
| `dynamodb.transact-write-items-first-fatal-defect-reported-depends-on-defect-class` | `4df2823` | ported | `DynamoDb/TransactWriteItemsFirstFatalDefectReportedDependsOnDefectClass.cs` |
| `dynamodb.transact-write-items-hundred-actions-cancelled-by-final-condition-check-rejected` | `5861b92` | ported | `DynamoDb/TransactWriteItemsHundredActionsCancelledByFinalConditionCheckRejected.cs` |
| `dynamodb.transact-write-items-hundred-mixed-actions-across-two-tables-all-apply` | `5861b92` | ported | `DynamoDb/TransactWriteItemsHundredMixedActionsAcrossTwoTablesAllApply.cs` |
| `dynamodb.transact-write-items-index-key-type-mismatch-cancels-not-validates` | `4df2823` | ported | `DynamoDb/TransactWriteItemsIndexKeyTypeMismatchCancelsNotValidates.cs` |
| `dynamodb.transact-write-items-invalid-table-name-names-member-path` | `4df2823` | ported | `DynamoDb/TransactWriteItemsInvalidTableNameNamesMemberPath.cs` |
| `dynamodb.transact-write-items-key-schema-mismatch-suppresses-sibling-cancellation-reason` | `abd0811` | ported | `DynamoDb/TransactWriteItemsKeySchemaMismatchSuppressesSiblingCancellationReason.cs` |
| `dynamodb.transact-write-items-lsi-sort-key-over-1024-bytes-rejected` | `f50b34c` | ported | `DynamoDb/TransactWriteItemsLsiSortKeyOver1024BytesRejected.cs` |
| `dynamodb.transact-write-items-maintain-gsi-and-lsi-entries` | `abd0811` | ported | `DynamoDb/TransactWriteItemsMaintainGsiAndLsiEntries.cs` |
| `dynamodb.transact-write-items-missing-table-is-resource-not-found` | `4df2823` | ported | `DynamoDb/TransactWriteItemsMissingTableIsResourceNotFound.cs` |
| `dynamodb.transact-write-items-mixed-condition-functions-commit` | `abd0811` | ported | `DynamoDb/TransactWriteItemsMixedConditionFunctionsCommit.cs` |
| `dynamodb.transact-write-items-near-4mb-aggregate-commits` | `4df2823` | ported | `DynamoDb/TransactWriteItemsNear4mbAggregateCommits.cs` |
| `dynamodb.transact-write-items-nested-aliased-reserved-words-and-document-functions-commit` | `abd0811` | ported | `DynamoDb/TransactWriteItemsNestedAliasedReservedWordsAndDocumentFunctionsCommit.cs` |
| `dynamodb.transact-write-items-nested-unaliased-reserved-word-in-condition-check-rejected` | `abd0811` | ported | `DynamoDb/TransactWriteItemsNestedUnaliasedReservedWordInConditionCheckRejected.cs` |
| `dynamodb.transact-write-items-nesting-violation-is-top-level-validation-not-cancellation` | `4df2823` | ported | `DynamoDb/TransactWriteItemsNestingViolationIsTopLevelValidationNotCancellation.cs` |
| `dynamodb.transact-write-items-over-the-item-cap-rejected` | `4df2823` | ported | `DynamoDb/TransactWriteItemsOverTheItemCapRejected.cs` |
| `dynamodb.transact-write-items-overlength-token-masks-other-violations-rejected` | `4df2823` | ported | `DynamoDb/TransactWriteItemsOverlengthTokenMasksOtherViolationsRejected.cs` |
| `dynamodb.transact-write-items-parenthesized-conditions-apply-and-cancel` | `4df2823` | ported | `DynamoDb/TransactWriteItemsParenthesizedConditionsApplyAndCancel.cs` |
| `dynamodb.transact-write-items-per-item-all-old-opt-in-across-condition-failures` | `abd0811` | ported | `DynamoDb/TransactWriteItemsPerItemAllOldOptInAcrossConditionFailures.cs` |
| `dynamodb.transact-write-items-put-and-update-accept-flat-409600-byte-item` | `4df2823` | ported | `DynamoDb/TransactWriteItemsPutAndUpdateAcceptFlat409600ByteItem.cs` |
| `dynamodb.transact-write-items-put-condition-value-nesting-depth-rejected` | `4df2823` | ported | `DynamoDb/TransactWriteItemsPutConditionValueNestingDepthRejected.cs` |
| `dynamodb.transact-write-items-put-delete-update-function-conditions-cancel-in-order` | `abd0811` | ported | `DynamoDb/TransactWriteItemsPutDeleteUpdateFunctionConditionsCancelInOrder.cs` |
| `dynamodb.transact-write-items-put-over-item-size-limit` | `4df2823` | ported | `DynamoDb/TransactWriteItemsPutOverItemSizeLimit.cs` |
| `dynamodb.transact-write-items-put-string-set-with-zero-members-rejected` | `4df2823` | ported | `DynamoDb/TransactWriteItemsPutStringSetWithZeroMembersRejected.cs` |
| `dynamodb.transact-write-items-remove-list-indexes-shift-the-list` | `f50b34c` | ported | `DynamoDb/TransactWriteItemsRemoveListIndexesShiftTheList.cs` |
| `dynamodb.transact-write-items-several-deletes-of-distinct-items-all-apply` | `4df2823` | ported | `DynamoDb/TransactWriteItemsSeveralDeletesOfDistinctItemsAllApply.cs` |
| `dynamodb.transact-write-items-spanning-a-creating-table-rejected-until-active` | `8105249` | ported | `DynamoDb/TransactWriteItemsSpanningACreatingTableRejectedUntilActive.cs` |
| `dynamodb.transact-write-items-token-replay-bills-exact-capacity-for-item-size` | `4df2823` | ported | `DynamoDb/TransactWriteItemsTokenReplayBillsExactCapacityForItemSize.cs` |
| `dynamodb.transact-write-items-unused-expression-attribute-value-on-second-action-rejected` | `4df2823` | ported | `DynamoDb/TransactWriteItemsUnusedExpressionAttributeValueOnSecondActionRejected.cs` |
| `dynamodb.transact-write-items-update-add-onto-stored-null-cancels-rejected` | `f50b34c` | ported | `DynamoDb/TransactWriteItemsUpdateAddOntoStoredNullCancelsRejected.cs` |
| `dynamodb.transact-write-items-update-attribute-not-exists-upserts` | `4df2823` | ported | `DynamoDb/TransactWriteItemsUpdateAttributeNotExistsUpserts.cs` |
| `dynamodb.transact-write-items-update-child-of-list-scalar-cancels-with-validation-error` | `abd0811` | ported | `DynamoDb/TransactWriteItemsUpdateChildOfListScalarCancelsWithValidationError.cs` |
| `dynamodb.transact-write-items-update-grows-item-over-size-limit` | `4df2823` | ported | `DynamoDb/TransactWriteItemsUpdateGrowsItemOverSizeLimit.cs` |
| `dynamodb.transact-write-items-update-key-and-empty-index-key-rejections` | `4df2823` | ported | `DynamoDb/TransactWriteItemsUpdateKeyAndEmptyIndexKeyRejections.cs` |
| `dynamodb.transact-write-items-update-over-size-limit-new-and-existing-item-both-regions` | `4df2823` | ported | `DynamoDb/TransactWriteItemsUpdateOverSizeLimitNewAndExistingItemBothRegions.cs` |
| `dynamodb.transact-write-items-update-runtime-arithmetic-error-reports-validation-error-reason` | `abd0811` | ported | `DynamoDb/TransactWriteItemsUpdateRuntimeArithmeticErrorReportsValidationErrorReason.cs` |
| `dynamodb.transact-write-items-update-shares-update-items-floor-bound-ceiling-at-a-short-key` | `abd0811` | ported | `DynamoDb/TransactWriteItemsUpdateSharesUpdateItemsFloorBoundCeilingAtAShortKey.cs` |
| `dynamodb.transact-write-items-update-table-name-over-1024-rejected` | `5861b92` | ported | `DynamoDb/TransactWriteItemsUpdateTableNameOver1024Rejected.cs` |
| `dynamodb.transact-write-items-vector-of-wrong-dimension-rejected` | `8105249` | ported | `DynamoDb/TransactWriteItemsVectorOfWrongDimensionRejected.cs` |
| `dynamodb.transact-write-multi-table-atomicity` | `4df2823` | ported | `DynamoDb/TransactWriteMultiTableAtomicity.cs` |
| `dynamodb.transact-write-null-arithmetic-and-number-delete-cancel-whole-transaction` | `5861b92` | ported | `DynamoDb/TransactWriteNullArithmeticAndNumberDeleteCancelWholeTransaction.cs` |
| `dynamodb.transact-write-on-drained-one-wcu-table-rejected` | `5861b92` | known gap: DynamoDbThroughput | `DynamoDb/TransactWriteOnDrainedOneWcuTableRejected.cs` |
| `dynamodb.transact-write-put-condition-name-placeholder-over-65535-rejected` | `5861b92` | ported | `DynamoDb/TransactWritePutConditionNamePlaceholderOver65535Rejected.cs` |
| `dynamodb.transact-write-skew-on-absent-keys-never-commits-both` | `4df2823` | ported | `DynamoDb/TransactWriteSkewOnAbsentKeysNeverCommitsBoth.cs` |
| `dynamodb.transact-write-stale-version-update-cancels-its-companion-put` | `4df2823` | ported | `DynamoDb/TransactWriteStaleVersionUpdateCancelsItsCompanionPut.cs` |
| `dynamodb.transact-write-token-dedupes-under-concurrent-submission` | `4df2823` | ported | `DynamoDb/TransactWriteTokenDedupesUnderConcurrentSubmission.cs` |
| `dynamodb.transact-write-token-replay-does-not-reapply` | `4df2823` | ported | `DynamoDb/TransactWriteTokenReplayDoesNotReapply.cs` |
| `dynamodb.transact-write-under-on-demand-ceiling-throttled-atomically-rejected` | `8105249` | known gap: DynamoDbThroughput | `DynamoDb/TransactWriteUnderOnDemandCeilingThrottledAtomicallyRejected.cs` |
| `dynamodb.transact-write-update-set-name-placeholder-over-65535-rejected` | `5861b92` | ported | `DynamoDb/TransactWriteUpdateSetNamePlaceholderOver65535Rejected.cs` |
| `dynamodb.transact-wrong-typed-key-cancels-and-empty-put-key-validates` | `4df2823` | ported | `DynamoDb/TransactWrongTypedKeyCancelsAndEmptyPutKeyValidates.cs` |
| `dynamodb.transactional-read-costs-double-a-strongly-consistent-read` | `4df2823` | ported | `DynamoDb/TransactionalReadCostsDoubleAStronglyConsistentRead.cs` |
| `dynamodb.ttl-configuration` | `4df2823` | ported | `DynamoDb/TtlConfiguration.cs` |
| `dynamodb.ttl-disable-within-modification-interval-rejected` | `4df2823` | ported | `DynamoDb/TtlDisableWithinModificationIntervalRejected.cs` |
| `dynamodb.ttl-enable-disable` | `4df2823` | ported | `DynamoDb/TtlEnableDisable.cs` |
| `dynamodb.ttl-expired-item-auto-deletion` | `4df2823` | ported | `DynamoDb/TtlExpiredItemAutoDeletion.cs` |
| `dynamodb.ttl-modification-interval-refusal-is-scoped-to-its-own-table-rejected` | `763441b` | ported | `DynamoDb/TtlModificationIntervalRefusalIsScopedToItsOwnTableRejected.cs` |
| `dynamodb.ttl-rename-while-enabled-rejected` | `4df2823` | ported | `DynamoDb/TtlRenameWhileEnabledRejected.cs` |
| `dynamodb.type-serializer-values-survive-put-and-consistent-get` | `f50b34c` | ported | `DynamoDb/TypeSerializerValuesSurvivePutAndConsistentGet.cs` |
| `dynamodb.unbalanced-parenthesized-condition-expression-rejected` | `4df2823` | ported | `DynamoDb/UnbalancedParenthesizedConditionExpressionRejected.cs` |
| `dynamodb.untag-resource-after-retagging-a-present-key-removes-it-from-the-table` | `abd0811` | ported | `DynamoDb/UntagResourceAfterRetaggingAPresentKeyRemovesItFromTheTable.cs` |
| `dynamodb.untag-resource-of-fresh-keys-restores-the-table-tags-listed-before` | `abd0811` | ported | `DynamoDb/UntagResourceOfFreshKeysRestoresTheTableTagsListedBefore.cs` |
| `dynamodb.untag-resource-tag-key-length-bounds-rejected` | `5861b92` | ported | `DynamoDb/UntagResourceTagKeyLengthBoundsRejected.cs` |
| `dynamodb.unused-expression-attribute-value-and-name-rejected` | `4df2823` | ported | `DynamoDb/UnusedExpressionAttributeValueAndNameRejected.cs` |
| `dynamodb.update-add-binary-set-merges-into-binary-set-attribute` | `5861b92` | ported | `DynamoDb/UpdateAddBinarySetMergesIntoBinarySetAttribute.cs` |
| `dynamodb.update-add-creates-missing-number-set-and-unions-overlapping-binary-set` | `abd0811` | ported | `DynamoDb/UpdateAddCreatesMissingNumberSetAndUnionsOverlappingBinarySet.cs` |
| `dynamodb.update-add-number-keeps-exact-decimal-digits` | `5861b92` | ported | `DynamoDb/UpdateAddNumberKeepsExactDecimalDigits.cs` |
| `dynamodb.update-add-number-set-onto-stored-number-set-unions-by-numeric-value` | `5861b92` | ported | `DynamoDb/UpdateAddNumberSetOntoStoredNumberSetUnionsByNumericValue.cs` |
| `dynamodb.update-add-onto-list-attribute-rejected` | `5861b92` | ported | `DynamoDb/UpdateAddOntoListAttributeRejected.cs` |
| `dynamodb.update-add-onto-map-nested-string-leaf-rejected` | `f50b34c` | ported | `DynamoDb/UpdateAddOntoMapNestedStringLeafRejected.cs` |
| `dynamodb.update-condition-between-binary-set-bounds-rejected` | `5861b92` | ported | `DynamoDb/UpdateConditionBetweenBinarySetBoundsRejected.cs` |
| `dynamodb.update-condition-in-list-matches-binary-attribute-by-exact-bytes` | `5861b92` | ported | `DynamoDb/UpdateConditionInListMatchesBinaryAttributeByExactBytes.cs` |
| `dynamodb.update-condition-list-literal-as-between-subject-rejected` | `f50b34c` | ported | `DynamoDb/UpdateConditionListLiteralAsBetweenSubjectRejected.cs` |
| `dynamodb.update-condition-ordering-comparator-with-list-operand-rejected` | `5861b92` | ported | `DynamoDb/UpdateConditionOrderingComparatorWithListOperandRejected.cs` |
| `dynamodb.update-condition-ordering-comparator-with-number-set-operand-rejected` | `5861b92` | ported | `DynamoDb/UpdateConditionOrderingComparatorWithNumberSetOperandRejected.cs` |
| `dynamodb.update-condition-ordering-with-string-set-operand-rejected` | `5861b92` | ported | `DynamoDb/UpdateConditionOrderingWithStringSetOperandRejected.cs` |
| `dynamodb.update-condition-size-of-nested-and-empty-list` | `f50b34c` | ported | `DynamoDb/UpdateConditionSizeOfNestedAndEmptyList.cs` |
| `dynamodb.update-condition-size-of-number-attribute-is-never-true` | `5861b92` | ported | `DynamoDb/UpdateConditionSizeOfNumberAttributeIsNeverTrue.cs` |
| `dynamodb.update-condition-size-of-string-set-tracks-distinct-members` | `5861b92` | ported | `DynamoDb/UpdateConditionSizeOfStringSetTracksDistinctMembers.cs` |
| `dynamodb.update-condition-string-between-is-inclusive-and-byte-ordered` | `5861b92` | ported | `DynamoDb/UpdateConditionStringBetweenIsInclusiveAndByteOrdered.cs` |
| `dynamodb.update-continuous-backups-nonexistent` | `4df2823` | ported | `DynamoDb/UpdateContinuousBackupsNonexistent.cs` |
| `dynamodb.update-contributor-insights-lowercase-action-rejected` | `5861b92` | ported | `DynamoDb/UpdateContributorInsightsLowercaseActionRejected.cs` |
| `dynamodb.update-delete-from-binary-scalar-attribute-rejected` | `5861b92` | ported | `DynamoDb/UpdateDeleteFromBinaryScalarAttributeRejected.cs` |
| `dynamodb.update-delete-last-set-element-removes-attribute` | `4df2823` | ported | `DynamoDb/UpdateDeleteLastSetElementRemovesAttribute.cs` |
| `dynamodb.update-delete-on-nested-map-path-rejected` | `5861b92` | ported | `DynamoDb/UpdateDeleteOnNestedMapPathRejected.cs` |
| `dynamodb.update-delete-set-absent-noop-partial-subset-and-full-preimage` | `abd0811` | ported | `DynamoDb/UpdateDeleteSetAbsentNoopPartialSubsetAndFullPreimage.cs` |
| `dynamodb.update-delete-set-members-from-boolean-attribute-rejected` | `5861b92` | ported | `DynamoDb/UpdateDeleteSetMembersFromBooleanAttributeRejected.cs` |
| `dynamodb.update-expression-301-additions-rejected-while-301-assignments-apply` | `f50b34c` | ported | `DynamoDb/UpdateExpression301AdditionsRejectedWhile301AssignmentsApply.cs` |
| `dynamodb.update-expression-add-delete-duplicate-set-operand-members-rejected` | `abd0811` | ported | `DynamoDb/UpdateExpressionAddDeleteDuplicateSetOperandMembersRejected.cs` |
| `dynamodb.update-expression-add-number` | `4df2823` | ported | `DynamoDb/UpdateExpressionAddNumber.cs` |
| `dynamodb.update-expression-add-to-set` | `4df2823` | ported | `DynamoDb/UpdateExpressionAddToSet.cs` |
| `dynamodb.update-expression-delete-from-set` | `4df2823` | ported | `DynamoDb/UpdateExpressionDeleteFromSet.cs` |
| `dynamodb.update-expression-malformed-syntax-rejected` | `4df2823` | ported | `DynamoDb/UpdateExpressionMalformedSyntaxRejected.cs` |
| `dynamodb.update-expression-remove` | `4df2823` | ported | `DynamoDb/UpdateExpressionRemove.cs` |
| `dynamodb.update-expression-set` | `4df2823` | ported | `DynamoDb/UpdateExpressionSet.cs` |
| `dynamodb.update-if-not-exists-binary-set-path-keeps-members` | `5861b92` | ported | `DynamoDb/UpdateIfNotExistsBinarySetPathKeepsMembers.cs` |
| `dynamodb.update-if-not-exists-nested-binary-set-keeps-and-seeds` | `f50b34c` | ported | `DynamoDb/UpdateIfNotExistsNestedBinarySetKeepsAndSeeds.cs` |
| `dynamodb.update-if-not-exists-number-set-keeps-existing-and-seeds-absent` | `5861b92` | ported | `DynamoDb/UpdateIfNotExistsNumberSetKeepsExistingAndSeedsAbsent.cs` |
| `dynamodb.update-if-not-exists-string-path-keeps-value-and-seeds-absent` | `5861b92` | ported | `DynamoDb/UpdateIfNotExistsStringPathKeepsValueAndSeedsAbsent.cs` |
| `dynamodb.update-item-add-and-delete-through-nested-placeholders-match-whole-item-exactly` | `abd0811` | ported | `DynamoDb/UpdateItemAddAndDeleteThroughNestedPlaceholdersMatchWholeItemExactly.cs` |
| `dynamodb.update-item-add-and-delete-through-nested-placeholders-reject-mismatched-leaf-types` | `abd0811` | ported | `DynamoDb/UpdateItemAddAndDeleteThroughNestedPlaceholdersRejectMismatchedLeafTypes.cs` |
| `dynamodb.update-item-add-arithmetic-result-exceeding-precision-rejected` | `abd0811` | ported | `DynamoDb/UpdateItemAddArithmeticResultExceedingPrecisionRejected.cs` |
| `dynamodb.update-item-add-binary-scalar-value-rejected` | `f50b34c` | ported | `DynamoDb/UpdateItemAddBinaryScalarValueRejected.cs` |
| `dynamodb.update-item-add-decimal-arithmetic-precision` | `abd0811` | ported | `DynamoDb/UpdateItemAddDecimalArithmeticPrecision.cs` |
| `dynamodb.update-item-add-delete-empty-set-operand-rejected` | `4df2823` | ported | `DynamoDb/UpdateItemAddDeleteEmptySetOperandRejected.cs` |
| `dynamodb.update-item-add-delete-empty-string-set-member-and-zero-length-binary-set-member` | `4df2823` | ported | `DynamoDb/UpdateItemAddDeleteEmptyStringSetMemberAndZeroLengthBinarySetMember.cs` |
| `dynamodb.update-item-add-delete-on-map-attribute-and-nested-arithmetic-type-mismatch-rejected` | `abd0811` | ported | `DynamoDb/UpdateItemAddDeleteOnMapAttributeAndNestedArithmeticTypeMismatchRejected.cs` |
| `dynamodb.update-item-add-delete-operand-type-rejects-list-and-string` | `abd0811` | ported | `DynamoDb/UpdateItemAddDeleteOperandTypeRejectsListAndString.cs` |
| `dynamodb.update-item-add-empty-number-and-binary-set-operand-rejected` | `abd0811` | ported | `DynamoDb/UpdateItemAddEmptyNumberAndBinarySetOperandRejected.cs` |
| `dynamodb.update-item-add-list-index-type-mismatch-and-missing-attribute-rejected` | `abd0811` | ported | `DynamoDb/UpdateItemAddListIndexTypeMismatchAndMissingAttributeRejected.cs` |
| `dynamodb.update-item-add-map-operand-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemAddMapOperandRejected.cs` |
| `dynamodb.update-item-add-null-operand-rejected` | `abd0811` | ported | `DynamoDb/UpdateItemAddNullOperandRejected.cs` |
| `dynamodb.update-item-add-on-list-index-arithmetic-vs-append-past-end` | `abd0811` | ported | `DynamoDb/UpdateItemAddOnListIndexArithmeticVsAppendPastEnd.cs` |
| `dynamodb.update-item-add-onto-stored-binary-attribute-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemAddOntoStoredBinaryAttributeRejected.cs` |
| `dynamodb.update-item-add-onto-stored-null-attribute-rejected` | `f50b34c` | ported | `DynamoDb/UpdateItemAddOntoStoredNullAttributeRejected.cs` |
| `dynamodb.update-item-add-onto-stored-string-attribute-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemAddOntoStoredStringAttributeRejected.cs` |
| `dynamodb.update-item-add-onto-string-rejected-and-streams-no-record` | `8105249` | ported | `DynamoDb/UpdateItemAddOntoStringRejectedAndStreamsNoRecord.cs` |
| `dynamodb.update-item-add-refuses-stored-boolean-attribute` | `5861b92` | ported | `DynamoDb/UpdateItemAddRefusesStoredBooleanAttribute.cs` |
| `dynamodb.update-item-add-string-set-onto-scalar-string-rejected` | `abd0811` | ported | `DynamoDb/UpdateItemAddStringSetOntoScalarStringRejected.cs` |
| `dynamodb.update-item-add-string-set-unions-with-stored-set` | `5861b92` | ported | `DynamoDb/UpdateItemAddStringSetUnionsWithStoredSet.cs` |
| `dynamodb.update-item-add-type-mismatch` | `4df2823` | ported | `DynamoDb/UpdateItemAddTypeMismatch.cs` |
| `dynamodb.update-item-addition-and-if-not-exists-overhead-ignores-growth-and-path-absence` | `abd0811` | ported | `DynamoDb/UpdateItemAdditionAndIfNotExistsOverheadIgnoresGrowthAndPathAbsence.cs` |
| `dynamodb.update-item-aliased-bracketed-name-in-two-clauses-overlap-rejected` | `f50b34c` | ported | `DynamoDb/UpdateItemAliasedBracketedNameInTwoClausesOverlapRejected.cs` |
| `dynamodb.update-item-aliased-bracketed-name-is-a-literal-top-level-attribute` | `f50b34c` | ported | `DynamoDb/UpdateItemAliasedBracketedNameIsALiteralTopLevelAttribute.cs` |
| `dynamodb.update-item-all-old-reflects-the-write-each-api-just-made` | `8105249` | ported | `DynamoDb/UpdateItemAllOldReflectsTheWriteEachApiJustMade.cs` |
| `dynamodb.update-item-and-transact-update-empty-gsi-and-lsi-keys-rejected` | `4df2823` | ported | `DynamoDb/UpdateItemAndTransactUpdateEmptyGsiAndLsiKeysRejected.cs` |
| `dynamodb.update-item-arithmetic-clause-overhead-ignores-operand-name-length-and-alias` | `abd0811` | ported | `DynamoDb/UpdateItemArithmeticClauseOverheadIgnoresOperandNameLengthAndAlias.cs` |
| `dynamodb.update-item-attribute-exists-and-comparison-condition-on-absent-key` | `abd0811` | ported | `DynamoDb/UpdateItemAttributeExistsAndComparisonConditionOnAbsentKey.cs` |
| `dynamodb.update-item-attribute-exists-holds-for-a-false-boolean` | `5861b92` | ported | `DynamoDb/UpdateItemAttributeExistsHoldsForAFalseBoolean.cs` |
| `dynamodb.update-item-attribute-exists-holds-on-binary-attribute-top-level-and-nested` | `5861b92` | ported | `DynamoDb/UpdateItemAttributeExistsHoldsOnBinaryAttributeTopLevelAndNested.cs` |
| `dynamodb.update-item-attribute-exists-holds-on-binary-set-in-map-and-list` | `f50b34c` | ported | `DynamoDb/UpdateItemAttributeExistsHoldsOnBinarySetInMapAndList.cs` |
| `dynamodb.update-item-attribute-exists-holds-on-empty-binary-and-binary-list-element` | `f50b34c` | ported | `DynamoDb/UpdateItemAttributeExistsHoldsOnEmptyBinaryAndBinaryListElement.cs` |
| `dynamodb.update-item-attribute-exists-holds-on-nested-list-and-null-element` | `8105249` | ported | `DynamoDb/UpdateItemAttributeExistsHoldsOnNestedListAndNullElement.cs` |
| `dynamodb.update-item-attribute-exists-holds-on-string-attribute-even-when-empty` | `5861b92` | ported | `DynamoDb/UpdateItemAttributeExistsHoldsOnStringAttributeEvenWhenEmpty.cs` |
| `dynamodb.update-item-attribute-exists-holds-on-string-set-attribute` | `5861b92` | ported | `DynamoDb/UpdateItemAttributeExistsHoldsOnStringSetAttribute.cs` |
| `dynamodb.update-item-attribute-exists-number-set-until-last-element-deleted` | `5861b92` | ported | `DynamoDb/UpdateItemAttributeExistsNumberSetUntilLastElementDeleted.cs` |
| `dynamodb.update-item-attribute-exists-on-binary-set-until-last-element-deleted` | `5861b92` | ported | `DynamoDb/UpdateItemAttributeExistsOnBinarySetUntilLastElementDeleted.cs` |
| `dynamodb.update-item-attribute-exists-on-empty-list-and-list-index` | `5861b92` | ported | `DynamoDb/UpdateItemAttributeExistsOnEmptyListAndListIndex.cs` |
| `dynamodb.update-item-attribute-exists-on-string-set-fails-once-delete-empties-it` | `8105249` | ported | `DynamoDb/UpdateItemAttributeExistsOnStringSetFailsOnceDeleteEmptiesIt.cs` |
| `dynamodb.update-item-attribute-exists-on-zero-number-gates-the-increment` | `5861b92` | ported | `DynamoDb/UpdateItemAttributeExistsOnZeroNumberGatesTheIncrement.cs` |
| `dynamodb.update-item-attribute-not-exists-accepts-stored-map-operand` | `5861b92` | ported | `DynamoDb/UpdateItemAttributeNotExistsAcceptsStoredMapOperand.cs` |
| `dynamodb.update-item-attribute-not-exists-accepts-stored-number-operand` | `5861b92` | ported | `DynamoDb/UpdateItemAttributeNotExistsAcceptsStoredNumberOperand.cs` |
| `dynamodb.update-item-attribute-not-exists-accepts-stored-string-operand` | `5861b92` | ported | `DynamoDb/UpdateItemAttributeNotExistsAcceptsStoredStringOperand.cs` |
| `dynamodb.update-item-attribute-not-exists-guards-string-set-creation-once` | `8105249` | ported | `DynamoDb/UpdateItemAttributeNotExistsGuardsStringSetCreationOnce.cs` |
| `dynamodb.update-item-attribute-not-exists-on-a-present-list-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemAttributeNotExistsOnAPresentListRejected.cs` |
| `dynamodb.update-item-attribute-not-exists-on-an-empty-list-rejected` | `f50b34c` | ported | `DynamoDb/UpdateItemAttributeNotExistsOnAnEmptyListRejected.cs` |
| `dynamodb.update-item-attribute-not-exists-on-binary-list-element-and-map-member` | `8105249` | ported | `DynamoDb/UpdateItemAttributeNotExistsOnBinaryListElementAndMapMember.cs` |
| `dynamodb.update-item-attribute-not-exists-on-binary-set-in-map-rejected` | `8105249` | ported | `DynamoDb/UpdateItemAttributeNotExistsOnBinarySetInMapRejected.cs` |
| `dynamodb.update-item-attribute-not-exists-on-binary-set-rejected-until-emptied` | `5861b92` | ported | `DynamoDb/UpdateItemAttributeNotExistsOnBinarySetRejectedUntilEmptied.cs` |
| `dynamodb.update-item-attribute-not-exists-on-false-bool-set-once-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemAttributeNotExistsOnFalseBoolSetOnceRejected.cs` |
| `dynamodb.update-item-attribute-not-exists-on-null-typed-attribute-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemAttributeNotExistsOnNullTypedAttributeRejected.cs` |
| `dynamodb.update-item-attribute-not-exists-on-number-set-rejected-until-members-deleted` | `5861b92` | ported | `DynamoDb/UpdateItemAttributeNotExistsOnNumberSetRejectedUntilMembersDeleted.cs` |
| `dynamodb.update-item-attribute-not-exists-on-present-binary-attribute-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemAttributeNotExistsOnPresentBinaryAttributeRejected.cs` |
| `dynamodb.update-item-attribute-not-exists-on-present-string-set-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemAttributeNotExistsOnPresentStringSetRejected.cs` |
| `dynamodb.update-item-attribute-type-binary-matches-b-not-bs` | `5861b92` | ported | `DynamoDb/UpdateItemAttributeTypeBinaryMatchesBNotBs.cs` |
| `dynamodb.update-item-attribute-type-binary-set-condition-matches-bs-only` | `5861b92` | ported | `DynamoDb/UpdateItemAttributeTypeBinarySetConditionMatchesBsOnly.cs` |
| `dynamodb.update-item-attribute-type-list-matches-only-l` | `5861b92` | ported | `DynamoDb/UpdateItemAttributeTypeListMatchesOnlyL.cs` |
| `dynamodb.update-item-attribute-type-list-on-a-map-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemAttributeTypeListOnAMapRejected.cs` |
| `dynamodb.update-item-attribute-type-lowercase-type-name-rejected` | `f50b34c` | ported | `DynamoDb/UpdateItemAttributeTypeLowercaseTypeNameRejected.cs` |
| `dynamodb.update-item-attribute-type-map-holds-for-empty-and-nested-maps` | `f50b34c` | ported | `DynamoDb/UpdateItemAttributeTypeMapHoldsForEmptyAndNestedMaps.cs` |
| `dynamodb.update-item-attribute-type-non-string-type-operand-rejected` | `f50b34c` | ported | `DynamoDb/UpdateItemAttributeTypeNonStringTypeOperandRejected.cs` |
| `dynamodb.update-item-attribute-type-number-guard-skips-a-number-set` | `5861b92` | ported | `DynamoDb/UpdateItemAttributeTypeNumberGuardSkipsANumberSet.cs` |
| `dynamodb.update-item-attribute-type-number-holds-on-precise-and-nested-numbers` | `8105249` | ported | `DynamoDb/UpdateItemAttributeTypeNumberHoldsOnPreciseAndNestedNumbers.cs` |
| `dynamodb.update-item-attribute-type-number-set-condition-guards-add-and-refuses-n` | `5861b92` | ported | `DynamoDb/UpdateItemAttributeTypeNumberSetConditionGuardsAddAndRefusesN.cs` |
| `dynamodb.update-item-attribute-type-number-type-operand-rejected` | `f50b34c` | ported | `DynamoDb/UpdateItemAttributeTypeNumberTypeOperandRejected.cs` |
| `dynamodb.update-item-attribute-type-string-condition-holds-for-empty-and-numeric-text` | `5861b92` | ported | `DynamoDb/UpdateItemAttributeTypeStringConditionHoldsForEmptyAndNumericText.cs` |
| `dynamodb.update-item-attribute-type-string-set-matches-only-ss` | `5861b92` | ported | `DynamoDb/UpdateItemAttributeTypeStringSetMatchesOnlySs.cs` |
| `dynamodb.update-item-attribute-updates-name-length-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemAttributeUpdatesNameLengthRejected.cs` |
| `dynamodb.update-item-attribute-updates-unknown-action-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemAttributeUpdatesUnknownActionRejected.cs` |
| `dynamodb.update-item-begins-with-bool-operand-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemBeginsWithBoolOperandRejected.cs` |
| `dynamodb.update-item-begins-with-list-element-path-and-index-past-end` | `f50b34c` | ported | `DynamoDb/UpdateItemBeginsWithListElementPathAndIndexPastEnd.cs` |
| `dynamodb.update-item-begins-with-number-set-operand-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemBeginsWithNumberSetOperandRejected.cs` |
| `dynamodb.update-item-begins-with-on-list-path-is-false-and-list-prefix-rejected` | `8105249` | ported | `DynamoDb/UpdateItemBeginsWithOnListPathIsFalseAndListPrefixRejected.cs` |
| `dynamodb.update-item-begins-with-on-number-attribute-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemBeginsWithOnNumberAttributeRejected.cs` |
| `dynamodb.update-item-begins-with-on-stored-list-map-set-and-bool-is-false` | `f50b34c` | ported | `DynamoDb/UpdateItemBeginsWithOnStoredListMapSetAndBoolIsFalse.cs` |
| `dynamodb.update-item-begins-with-on-stored-list-rejected-while-its-first-element-applies` | `f50b34c` | ported | `DynamoDb/UpdateItemBeginsWithOnStoredListRejectedWhileItsFirstElementApplies.cs` |
| `dynamodb.update-item-begins-with-on-stored-map-rejected-while-its-string-member-applies` | `f50b34c` | ported | `DynamoDb/UpdateItemBeginsWithOnStoredMapRejectedWhileItsStringMemberApplies.cs` |
| `dynamodb.update-item-begins-with-on-stored-string-set-rejected-while-contains-member-applies` | `f50b34c` | ported | `DynamoDb/UpdateItemBeginsWithOnStoredStringSetRejectedWhileContainsMemberApplies.cs` |
| `dynamodb.update-item-begins-with-on-string-set-attribute-fails-condition` | `f50b34c` | ported | `DynamoDb/UpdateItemBeginsWithOnStringSetAttributeFailsCondition.cs` |
| `dynamodb.update-item-begins-with-string-prefix-gates-the-write` | `5861b92` | ported | `DynamoDb/UpdateItemBeginsWithStringPrefixGatesTheWrite.cs` |
| `dynamodb.update-item-begins-with-whole-value-prefix-matches-one-longer-fails` | `f50b34c` | ported | `DynamoDb/UpdateItemBeginsWithWholeValuePrefixMatchesOneLongerFails.cs` |
| `dynamodb.update-item-between-on-number-orders-numerically-inclusive` | `5861b92` | ported | `DynamoDb/UpdateItemBetweenOnNumberOrdersNumericallyInclusive.cs` |
| `dynamodb.update-item-between-with-boolean-bounds-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemBetweenWithBooleanBoundsRejected.cs` |
| `dynamodb.update-item-bool-condition-value-exists-form-and-expression-equality-return-values` | `abd0811` | ported | `DynamoDb/UpdateItemBoolConditionValueExistsFormAndExpressionEqualityReturnValues.cs` |
| `dynamodb.update-item-capped-counter-admits-exactly-the-cap-of-ten-concurrent-increments` | `763441b` | ported | `DynamoDb/UpdateItemCappedCounterAdmitsExactlyTheCapOfTenConcurrentIncrements.cs` |
| `dynamodb.update-item-chained-arithmetic-operators-on-list-index-rejected` | `4df2823` | ported | `DynamoDb/UpdateItemChainedArithmeticOperatorsOnListIndexRejected.cs` |
| `dynamodb.update-item-clause-overhead-ignores-operand-value-and-removed-members` | `abd0811` | ported | `DynamoDb/UpdateItemClauseOverheadIgnoresOperandValueAndRemovedMembers.cs` |
| `dynamodb.update-item-condition-arithmetic-operand-rejected` | `f50b34c` | ported | `DynamoDb/UpdateItemConditionArithmeticOperandRejected.cs` |
| `dynamodb.update-item-condition-attribute-exists-on-map-and-its-keys` | `5861b92` | ported | `DynamoDb/UpdateItemConditionAttributeExistsOnMapAndItsKeys.cs` |
| `dynamodb.update-item-condition-attribute-exists-on-string-set-value-placeholder-rejected` | `f50b34c` | ported | `DynamoDb/UpdateItemConditionAttributeExistsOnStringSetValuePlaceholderRejected.cs` |
| `dynamodb.update-item-condition-attribute-not-exists-on-binary-value-placeholder-rejected` | `f50b34c` | ported | `DynamoDb/UpdateItemConditionAttributeNotExistsOnBinaryValuePlaceholderRejected.cs` |
| `dynamodb.update-item-condition-attribute-type-on-list-element-index-paths` | `8105249` | ported | `DynamoDb/UpdateItemConditionAttributeTypeOnListElementIndexPaths.cs` |
| `dynamodb.update-item-condition-begins-with-binary-byte-prefix` | `abd0811` | ported | `DynamoDb/UpdateItemConditionBeginsWithBinaryBytePrefix.cs` |
| `dynamodb.update-item-condition-begins-with-binary-set-operand-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemConditionBeginsWithBinarySetOperandRejected.cs` |
| `dynamodb.update-item-condition-begins-with-list-operand-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemConditionBeginsWithListOperandRejected.cs` |
| `dynamodb.update-item-condition-begins-with-map-operand-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemConditionBeginsWithMapOperandRejected.cs` |
| `dynamodb.update-item-condition-begins-with-null-operand-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemConditionBeginsWithNullOperandRejected.cs` |
| `dynamodb.update-item-condition-begins-with-on-stored-string-set-fails-the-write` | `f50b34c` | ported | `DynamoDb/UpdateItemConditionBeginsWithOnStoredStringSetFailsTheWrite.cs` |
| `dynamodb.update-item-condition-begins-with-prefix-path-to-string-set-fails-the-write` | `f50b34c` | ported | `DynamoDb/UpdateItemConditionBeginsWithPrefixPathToStringSetFailsTheWrite.cs` |
| `dynamodb.update-item-condition-begins-with-reads-prefix-from-another-attribute` | `f50b34c` | ported | `DynamoDb/UpdateItemConditionBeginsWithReadsPrefixFromAnotherAttribute.cs` |
| `dynamodb.update-item-condition-begins-with-string-set-operand-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemConditionBeginsWithStringSetOperandRejected.cs` |
| `dynamodb.update-item-condition-begins-with-whole-list-fails-while-its-element-matches` | `f50b34c` | ported | `DynamoDb/UpdateItemConditionBeginsWithWholeListFailsWhileItsElementMatches.cs` |
| `dynamodb.update-item-condition-between-list-operand-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemConditionBetweenListOperandRejected.cs` |
| `dynamodb.update-item-condition-between-map-bounds-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemConditionBetweenMapBoundsRejected.cs` |
| `dynamodb.update-item-condition-between-orders-binary-as-unsigned-bytes` | `5861b92` | ported | `DynamoDb/UpdateItemConditionBetweenOrdersBinaryAsUnsignedBytes.cs` |
| `dynamodb.update-item-condition-between-string-set-operands-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemConditionBetweenStringSetOperandsRejected.cs` |
| `dynamodb.update-item-condition-compares-size-of-two-attributes` | `f50b34c` | ported | `DynamoDb/UpdateItemConditionComparesSizeOfTwoAttributes.cs` |
| `dynamodb.update-item-condition-contains-binary-set-whole-member-only` | `5861b92` | ported | `DynamoDb/UpdateItemConditionContainsBinarySetWholeMemberOnly.cs` |
| `dynamodb.update-item-condition-contains-null-operand-matches-null-list-element` | `8105249` | ported | `DynamoDb/UpdateItemConditionContainsNullOperandMatchesNullListElement.cs` |
| `dynamodb.update-item-condition-contains-number-set-member-by-value` | `5861b92` | ported | `DynamoDb/UpdateItemConditionContainsNumberSetMemberByValue.cs` |
| `dynamodb.update-item-condition-contains-on-binary-attribute-matches-contiguous-bytes` | `5861b92` | ported | `DynamoDb/UpdateItemConditionContainsOnBinaryAttributeMatchesContiguousBytes.cs` |
| `dynamodb.update-item-condition-contains-on-bool-attribute-fails-the-condition` | `5861b92` | ported | `DynamoDb/UpdateItemConditionContainsOnBoolAttributeFailsTheCondition.cs` |
| `dynamodb.update-item-condition-contains-on-list-element-paths` | `8105249` | ported | `DynamoDb/UpdateItemConditionContainsOnListElementPaths.cs` |
| `dynamodb.update-item-condition-contains-on-literal-list-operand-matches-whole-elements` | `f50b34c` | ported | `DynamoDb/UpdateItemConditionContainsOnLiteralListOperandMatchesWholeElements.cs` |
| `dynamodb.update-item-condition-contains-on-literal-map-operand-fails-the-write` | `f50b34c` | ported | `DynamoDb/UpdateItemConditionContainsOnLiteralMapOperandFailsTheWrite.cs` |
| `dynamodb.update-item-condition-contains-on-literal-number-operand-fails-the-write` | `f50b34c` | ported | `DynamoDb/UpdateItemConditionContainsOnLiteralNumberOperandFailsTheWrite.cs` |
| `dynamodb.update-item-condition-contains-on-number-attribute-fails-the-write` | `5861b92` | ported | `DynamoDb/UpdateItemConditionContainsOnNumberAttributeFailsTheWrite.cs` |
| `dynamodb.update-item-condition-contains-on-stored-map-attribute-never-matches` | `5861b92` | ported | `DynamoDb/UpdateItemConditionContainsOnStoredMapAttributeNeverMatches.cs` |
| `dynamodb.update-item-condition-contains-on-string-set-matches-whole-elements-only` | `5861b92` | ported | `DynamoDb/UpdateItemConditionContainsOnStringSetMatchesWholeElementsOnly.cs` |
| `dynamodb.update-item-condition-contains-on-string-with-number-operand-rejected` | `f50b34c` | ported | `DynamoDb/UpdateItemConditionContainsOnStringWithNumberOperandRejected.cs` |
| `dynamodb.update-item-condition-contains-reads-member-from-another-attribute` | `f50b34c` | ported | `DynamoDb/UpdateItemConditionContainsReadsMemberFromAnotherAttribute.cs` |
| `dynamodb.update-item-condition-contains-string-operand-substring-versus-set-element` | `5861b92` | ported | `DynamoDb/UpdateItemConditionContainsStringOperandSubstringVersusSetElement.cs` |
| `dynamodb.update-item-condition-expression-301-operators-rejected` | `f50b34c` | ported | `DynamoDb/UpdateItemConditionExpression301OperatorsRejected.cs` |
| `dynamodb.update-item-condition-expression-over-4096-bytes-rejected` | `4df2823` | ported | `DynamoDb/UpdateItemConditionExpressionOver4096BytesRejected.cs` |
| `dynamodb.update-item-condition-failure-surfaces-nested-item-on-deep-path` | `abd0811` | ported | `DynamoDb/UpdateItemConditionFailureSurfacesNestedItemOnDeepPath.cs` |
| `dynamodb.update-item-condition-in-compares-numbers-by-value-and-type` | `5861b92` | ported | `DynamoDb/UpdateItemConditionInComparesNumbersByValueAndType.cs` |
| `dynamodb.update-item-condition-in-list-admits-string-member-only-on-exact-match` | `5861b92` | ported | `DynamoDb/UpdateItemConditionInListAdmitsStringMemberOnlyOnExactMatch.cs` |
| `dynamodb.update-item-condition-in-list-matches-map-attribute-by-whole-value` | `5861b92` | ported | `DynamoDb/UpdateItemConditionInListMatchesMapAttributeByWholeValue.cs` |
| `dynamodb.update-item-condition-in-matches-list-operand-by-ordered-value` | `5861b92` | ported | `DynamoDb/UpdateItemConditionInMatchesListOperandByOrderedValue.cs` |
| `dynamodb.update-item-condition-in-over-bool-values-matches-by-type` | `5861b92` | ported | `DynamoDb/UpdateItemConditionInOverBoolValuesMatchesByType.cs` |
| `dynamodb.update-item-condition-list-null-bool-equality-and-in-over-map` | `abd0811` | ported | `DynamoDb/UpdateItemConditionListNullBoolEqualityAndInOverMap.cs` |
| `dynamodb.update-item-condition-ordering-on-boolean-operand-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemConditionOrderingOnBooleanOperandRejected.cs` |
| `dynamodb.update-item-condition-orders-binary-attribute-as-unsigned-bytes` | `5861b92` | ported | `DynamoDb/UpdateItemConditionOrdersBinaryAttributeAsUnsignedBytes.cs` |
| `dynamodb.update-item-condition-size-as-in-operand-gates-write` | `f50b34c` | ported | `DynamoDb/UpdateItemConditionSizeAsInOperandGatesWrite.cs` |
| `dynamodb.update-item-condition-size-counts-binary-set-members-and-rejects-byte-count` | `5861b92` | ported | `DynamoDb/UpdateItemConditionSizeCountsBinarySetMembersAndRejectsByteCount.cs` |
| `dynamodb.update-item-condition-size-of-binary-counts-bytes` | `5861b92` | ported | `DynamoDb/UpdateItemConditionSizeOfBinaryCountsBytes.cs` |
| `dynamodb.update-item-condition-size-of-map-counts-direct-children` | `5861b92` | ported | `DynamoDb/UpdateItemConditionSizeOfMapCountsDirectChildren.cs` |
| `dynamodb.update-item-condition-size-of-number-bool-null-attribute-fails-the-write` | `8105249` | ported | `DynamoDb/UpdateItemConditionSizeOfNumberBoolNullAttributeFailsTheWrite.cs` |
| `dynamodb.update-item-condition-string-lexicographic-comparison` | `abd0811` | ported | `DynamoDb/UpdateItemConditionStringLexicographicComparison.cs` |
| `dynamodb.update-item-condition-through-number-set-index-fails-rejected` | `f50b34c` | ported | `DynamoDb/UpdateItemConditionThroughNumberSetIndexFailsRejected.cs` |
| `dynamodb.update-item-condition-type-mismatch-and-missing-attribute-evaluate-false` | `abd0811` | ported | `DynamoDb/UpdateItemConditionTypeMismatchAndMissingAttributeEvaluateFalse.cs` |
| `dynamodb.update-item-contains-on-list-of-lists-matches-whole-inner-list` | `8105249` | ported | `DynamoDb/UpdateItemContainsOnListOfListsMatchesWholeInnerList.cs` |
| `dynamodb.update-item-contains-on-nested-map-attribute-fails-while-list-holding-it-applies` | `8105249` | ported | `DynamoDb/UpdateItemContainsOnNestedMapAttributeFailsWhileListHoldingItApplies.cs` |
| `dynamodb.update-item-contains-on-nested-number-fails-while-number-list-contains-it` | `8105249` | ported | `DynamoDb/UpdateItemContainsOnNestedNumberFailsWhileNumberListContainsIt.cs` |
| `dynamodb.update-item-contains-on-stored-map-rejected-for-its-key-and-its-value` | `f50b34c` | ported | `DynamoDb/UpdateItemContainsOnStoredMapRejectedForItsKeyAndItsValue.cs` |
| `dynamodb.update-item-contains-on-stored-number-rejected-while-string-twin-applies` | `f50b34c` | ported | `DynamoDb/UpdateItemContainsOnStoredNumberRejectedWhileStringTwinApplies.cs` |
| `dynamodb.update-item-contains-set-operand-against-set-path-is-false` | `f50b34c` | ported | `DynamoDb/UpdateItemContainsSetOperandAgainstSetPathIsFalse.cs` |
| `dynamodb.update-item-creates-and-grows-items-across-the-1kb-write-capacity-boundary` | `abd0811` | known gap: EmulatorBudget | `DynamoDb/UpdateItemCreatesAndGrowsItemsAcrossThe1kbWriteCapacityBoundary.cs` |
| `dynamodb.update-item-delete-action-removes-number-set-members-by-numeric-value` | `5861b92` | ported | `DynamoDb/UpdateItemDeleteActionRemovesNumberSetMembersByNumericValue.cs` |
| `dynamodb.update-item-delete-action-subtracts-members-from-binary-set` | `5861b92` | ported | `DynamoDb/UpdateItemDeleteActionSubtractsMembersFromBinarySet.cs` |
| `dynamodb.update-item-delete-boolean-value-rejected` | `f50b34c` | ported | `DynamoDb/UpdateItemDeleteBooleanValueRejected.cs` |
| `dynamodb.update-item-delete-list-operand-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemDeleteListOperandRejected.cs` |
| `dynamodb.update-item-delete-map-value-rejected` | `f50b34c` | ported | `DynamoDb/UpdateItemDeleteMapValueRejected.cs` |
| `dynamodb.update-item-delete-set-members-from-null-attribute-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemDeleteSetMembersFromNullAttributeRejected.cs` |
| `dynamodb.update-item-delete-set-operand-onto-number-attribute-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemDeleteSetOperandOntoNumberAttributeRejected.cs` |
| `dynamodb.update-item-delete-string-operand-on-absent-item` | `abd0811` | ported | `DynamoDb/UpdateItemDeleteStringOperandOnAbsentItem.cs` |
| `dynamodb.update-item-delete-subset-from-stored-string-attribute-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemDeleteSubsetFromStoredStringAttributeRejected.cs` |
| `dynamodb.update-item-expression-substitution-total-size-over-2mb-rejected` | `4df2823` | ported | `DynamoDb/UpdateItemExpressionSubstitutionTotalSizeOver2mbRejected.cs` |
| `dynamodb.update-item-false-condition-with-total-capacity-rejected` | `8105249` | ported | `DynamoDb/UpdateItemFalseConditionWithTotalCapacityRejected.cs` |
| `dynamodb.update-item-floor-guarded-decrement-below-zero-rejected` | `8105249` | ported | `DynamoDb/UpdateItemFloorGuardedDecrementBelowZeroRejected.cs` |
| `dynamodb.update-item-growth-over-size-limit-with-all-projected-lsi-entry` | `4df2823` | ported | `DynamoDb/UpdateItemGrowthOverSizeLimitWithAllProjectedLsiEntry.cs` |
| `dynamodb.update-item-gsi-key-move-recharges-an-all-projected-lsi` | `abd0811` | known gap: EmulatorBudget | `DynamoDb/UpdateItemGsiKeyMoveRechargesAnAllProjectedLsi.cs` |
| `dynamodb.update-item-gsi-partition-key-value-over-2048-bytes-rejected` | `abd0811` | known gap: EmulatorBudget | `DynamoDb/UpdateItemGsiPartitionKeyValueOver2048BytesRejected.cs` |
| `dynamodb.update-item-if-not-exists-binary-operand-keeps-stored-bytes` | `5861b92` | ported | `DynamoDb/UpdateItemIfNotExistsBinaryOperandKeepsStoredBytes.cs` |
| `dynamodb.update-item-if-not-exists-charge-only-refused-on-existing-target` | `abd0811` | ported | `DynamoDb/UpdateItemIfNotExistsChargeOnlyRefusedOnExistingTarget.cs` |
| `dynamodb.update-item-if-not-exists-document-path-fallback-and-existing-subtract` | `4df2823` | ported | `DynamoDb/UpdateItemIfNotExistsDocumentPathFallbackAndExistingSubtract.cs` |
| `dynamodb.update-item-if-not-exists-keeps-stored-false-boolean` | `5861b92` | ported | `DynamoDb/UpdateItemIfNotExistsKeepsStoredFalseBoolean.cs` |
| `dynamodb.update-item-if-not-exists-keeps-stored-list-and-seeds-absent-one` | `5861b92` | ported | `DynamoDb/UpdateItemIfNotExistsKeepsStoredListAndSeedsAbsentOne.cs` |
| `dynamodb.update-item-if-not-exists-map-operand-keeps-stored-map` | `5861b92` | ported | `DynamoDb/UpdateItemIfNotExistsMapOperandKeepsStoredMap.cs` |
| `dynamodb.update-item-if-not-exists-on-list-element-keeps-present-and-appends-absent` | `f50b34c` | ported | `DynamoDb/UpdateItemIfNotExistsOnListElementKeepsPresentAndAppendsAbsent.cs` |
| `dynamodb.update-item-if-not-exists-on-list-element-number-set` | `f50b34c` | ported | `DynamoDb/UpdateItemIfNotExistsOnListElementNumberSet.cs` |
| `dynamodb.update-item-if-not-exists-on-number-types-the-fallback-only-when-chosen` | `5861b92` | ported | `DynamoDb/UpdateItemIfNotExistsOnNumberTypesTheFallbackOnlyWhenChosen.cs` |
| `dynamodb.update-item-if-not-exists-on-string-set-empty-fallback-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemIfNotExistsOnStringSetEmptyFallbackRejected.cs` |
| `dynamodb.update-item-if-not-exists-second-operand-missing-attribute-rejected` | `4df2823` | ported | `DynamoDb/UpdateItemIfNotExistsSecondOperandMissingAttributeRejected.cs` |
| `dynamodb.update-item-if-not-exists-size-checked-before-condition` | `4df2823` | ported | `DynamoDb/UpdateItemIfNotExistsSizeCheckedBeforeCondition.cs` |
| `dynamodb.update-item-if-not-exists-through-set-index-takes-the-fallback` | `f50b34c` | ported | `DynamoDb/UpdateItemIfNotExistsThroughSetIndexTakesTheFallback.cs` |
| `dynamodb.update-item-if-not-exists-treats-stored-null-as-present` | `5861b92` | ported | `DynamoDb/UpdateItemIfNotExistsTreatsStoredNullAsPresent.cs` |
| `dynamodb.update-item-in-condition-matches-binary-set-by-value` | `5861b92` | ported | `DynamoDb/UpdateItemInConditionMatchesBinarySetByValue.cs` |
| `dynamodb.update-item-in-condition-matches-stored-null-but-not-absent-attribute` | `5861b92` | ported | `DynamoDb/UpdateItemInConditionMatchesStoredNullButNotAbsentAttribute.cs` |
| `dynamodb.update-item-in-condition-matches-string-set-by-set-equality` | `5861b92` | ported | `DynamoDb/UpdateItemInConditionMatchesStringSetBySetEquality.cs` |
| `dynamodb.update-item-in-condition-on-number-set-rejects-subset-superset-and-string-set` | `5861b92` | ported | `DynamoDb/UpdateItemInConditionOnNumberSetRejectsSubsetSupersetAndStringSet.cs` |
| `dynamodb.update-item-increment-on-large-item-throttled-at-one-wcu-rejected` | `5861b92` | known gap: DynamoDbThroughput | `DynamoDb/UpdateItemIncrementOnLargeItemThrottledAtOneWcuRejected.cs` |
| `dynamodb.update-item-index-capacity-ladder-follows-key-vs-projected-change` | `4df2823` | known gap: EmulatorBudget | `DynamoDb/UpdateItemIndexCapacityLadderFollowsKeyVsProjectedChange.cs` |
| `dynamodb.update-item-key-attribute-immutable` | `4df2823` | ported | `DynamoDb/UpdateItemKeyAttributeImmutable.cs` |
| `dynamodb.update-item-key-schema-mismatch` | `4df2823` | ported | `DynamoDb/UpdateItemKeySchemaMismatch.cs` |
| `dynamodb.update-item-legacy-delete-and-arithmetic-set-on-hash-key-rejected` | `abd0811` | ported | `DynamoDb/UpdateItemLegacyDeleteAndArithmeticSetOnHashKeyRejected.cs` |
| `dynamodb.update-item-list-append-binary-set-value-operand-rejected` | `f50b34c` | ported | `DynamoDb/UpdateItemListAppendBinarySetValueOperandRejected.cs` |
| `dynamodb.update-item-list-append-boolean-value-operand-rejected` | `f50b34c` | ported | `DynamoDb/UpdateItemListAppendBooleanValueOperandRejected.cs` |
| `dynamodb.update-item-list-append-into-nested-list-element-refused-on-string-element` | `f50b34c` | ported | `DynamoDb/UpdateItemListAppendIntoNestedListElementRefusedOnStringElement.cs` |
| `dynamodb.update-item-list-append-null-value-operand-rejected` | `f50b34c` | ported | `DynamoDb/UpdateItemListAppendNullValueOperandRejected.cs` |
| `dynamodb.update-item-list-append-number-set-value-operand-rejected` | `f50b34c` | ported | `DynamoDb/UpdateItemListAppendNumberSetValueOperandRejected.cs` |
| `dynamodb.update-item-list-append-of-a-list-with-itself-doubles-it` | `f50b34c` | ported | `DynamoDb/UpdateItemListAppendOfAListWithItselfDoublesIt.cs` |
| `dynamodb.update-item-list-append-of-two-values-replaces-stored-string` | `f50b34c` | ported | `DynamoDb/UpdateItemListAppendOfTwoValuesReplacesStoredString.cs` |
| `dynamodb.update-item-list-append-on-absent-nested-map-key-rejected` | `f50b34c` | ported | `DynamoDb/UpdateItemListAppendOnAbsentNestedMapKeyRejected.cs` |
| `dynamodb.update-item-list-append-on-null-attribute-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemListAppendOnNullAttributeRejected.cs` |
| `dynamodb.update-item-list-append-on-stored-number-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemListAppendOnStoredNumberRejected.cs` |
| `dynamodb.update-item-list-append-on-string-set-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemListAppendOnStringSetRejected.cs` |
| `dynamodb.update-item-list-index-set-target-charge-below-plain-set` | `abd0811` | ported | `DynamoDb/UpdateItemListIndexSetTargetChargeBelowPlainSet.cs` |
| `dynamodb.update-item-list-of-lists-index-paths-set-remove-and-condition` | `5861b92` | ported | `DynamoDb/UpdateItemListOfListsIndexPathsSetRemoveAndCondition.cs` |
| `dynamodb.update-item-lsi-key-type-mismatch-rejected` | `4df2823` | ported | `DynamoDb/UpdateItemLsiKeyTypeMismatchRejected.cs` |
| `dynamodb.update-item-lsi-sort-key-move-and-combined-gsi-lsi-move` | `4df2823` | ported | `DynamoDb/UpdateItemLsiSortKeyMoveAndCombinedGsiLsiMove.cs` |
| `dynamodb.update-item-lsi-sort-key-over-1024-bytes-rejected` | `f50b34c` | ported | `DynamoDb/UpdateItemLsiSortKeyOver1024BytesRejected.cs` |
| `dynamodb.update-item-malformed-or-overflowing-number-rejected` | `4df2823` | ported | `DynamoDb/UpdateItemMalformedOrOverflowingNumberRejected.cs` |
| `dynamodb.update-item-many-clause-combo-updated-new-omits-out-of-bounds-list-append` | `abd0811` | ported | `DynamoDb/UpdateItemManyClauseComboUpdatedNewOmitsOutOfBoundsListAppend.cs` |
| `dynamodb.update-item-meters-vector-bytes-only-when-indexed-data-changes` | `8105249` | ported | `DynamoDb/UpdateItemMetersVectorBytesOnlyWhenIndexedDataChanges.cs` |
| `dynamodb.update-item-missing-sort-key-with-partition-key-set-precedence-rejected` | `763441b` | ported | `DynamoDb/UpdateItemMissingSortKeyWithPartitionKeySetPrecedenceRejected.cs` |
| `dynamodb.update-item-mixing-attribute-updates-and-expression-rejected` | `4df2823` | ported | `DynamoDb/UpdateItemMixingAttributeUpdatesAndExpressionRejected.cs` |
| `dynamodb.update-item-multiple-simultaneous-key-violations-reports-one` | `abd0811` | ported | `DynamoDb/UpdateItemMultipleSimultaneousKeyViolationsReportsOne.cs` |
| `dynamodb.update-item-nested-arithmetic-mixed-clauses-and-if-not-exists-parent` | `4df2823` | ported | `DynamoDb/UpdateItemNestedArithmeticMixedClausesAndIfNotExistsParent.cs` |
| `dynamodb.update-item-nested-function-operand-rejected` | `abd0811` | ported | `DynamoDb/UpdateItemNestedFunctionOperandRejected.cs` |
| `dynamodb.update-item-nested-map-list-path-returns-only-the-touched-leaf` | `5861b92` | ported | `DynamoDb/UpdateItemNestedMapListPathReturnsOnlyTheTouchedLeaf.cs` |
| `dynamodb.update-item-nested-path-into-binary-set-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemNestedPathIntoBinarySetRejected.cs` |
| `dynamodb.update-item-nested-path-set-target-charge-below-plain-set` | `abd0811` | ported | `DynamoDb/UpdateItemNestedPathSetTargetChargeBelowPlainSet.cs` |
| `dynamodb.update-item-number-comparison-exact-beyond-double-precision` | `5861b92` | ported | `DynamoDb/UpdateItemNumberComparisonExactBeyondDoublePrecision.cs` |
| `dynamodb.update-item-number-set-condition-exact-at-full-precision` | `4df2823` | ported | `DynamoDb/UpdateItemNumberSetConditionExactAtFullPrecision.cs` |
| `dynamodb.update-item-numeric-set-precision-preserved` | `4df2823` | ported | `DynamoDb/UpdateItemNumericSetPrecisionPreserved.cs` |
| `dynamodb.update-item-on-an-absent-key-streams-an-insert-then-a-modify` | `5861b92` | ported | `DynamoDb/UpdateItemOnAnAbsentKeyStreamsAnInsertThenAModify.cs` |
| `dynamodb.update-item-on-an-item-a-transaction-holds-rejected` | `8105249` | known gap: DynamoDbTransactionConflicts | `DynamoDb/UpdateItemOnAnItemATransactionHoldsRejected.cs` |
| `dynamodb.update-item-ordering-between-two-stored-number-set-paths` | `f50b34c` | ported | `DynamoDb/UpdateItemOrderingBetweenTwoStoredNumberSetPaths.cs` |
| `dynamodb.update-item-ordering-comparison-against-binary-set-operand-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemOrderingComparisonAgainstBinarySetOperandRejected.cs` |
| `dynamodb.update-item-ordering-comparison-with-null-operand-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemOrderingComparisonWithNullOperandRejected.cs` |
| `dynamodb.update-item-remove-index-on-number-set-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemRemoveIndexOnNumberSetRejected.cs` |
| `dynamodb.update-item-remove-list-index-cost-is-independent-of-index-digit-count` | `abd0811` | ported | `DynamoDb/UpdateItemRemoveListIndexCostIsIndependentOfIndexDigitCount.cs` |
| `dynamodb.update-item-remove-list-index-on-binary-set-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemRemoveListIndexOnBinarySetRejected.cs` |
| `dynamodb.update-item-remove-list-index-on-bool-attribute-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemRemoveListIndexOnBoolAttributeRejected.cs` |
| `dynamodb.update-item-remove-list-index-on-null-attribute-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemRemoveListIndexOnNullAttributeRejected.cs` |
| `dynamodb.update-item-remove-list-index-on-stored-number-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemRemoveListIndexOnStoredNumberRejected.cs` |
| `dynamodb.update-item-remove-list-index-on-string-set-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemRemoveListIndexOnStringSetRejected.cs` |
| `dynamodb.update-item-remove-missing-map-key-noop-and-set-empty-list-index` | `4df2823` | ported | `DynamoDb/UpdateItemRemoveMissingMapKeyNoopAndSetEmptyListIndex.cs` |
| `dynamodb.update-item-reports-consumed-capacity-only-when-requested` | `8105249` | ported | `DynamoDb/UpdateItemReportsConsumedCapacityOnlyWhenRequested.cs` |
| `dynamodb.update-item-request-shape-byte-charges-by-clause-kind` | `4df2823` | ported | `DynamoDb/UpdateItemRequestShapeByteChargesByClauseKind.cs` |
| `dynamodb.update-item-return-values-distinguishes-all-five-arms` | `4df2823` | ported | `DynamoDb/UpdateItemReturnValuesDistinguishesAllFiveArms.cs` |
| `dynamodb.update-item-return-values-omit-attributes-when-no-value-qualifies` | `4df2823` | ported | `DynamoDb/UpdateItemReturnValuesOmitAttributesWhenNoValueQualifies.cs` |
| `dynamodb.update-item-return-values-pin-deep-nested-leaf-updates` | `abd0811` | ported | `DynamoDb/UpdateItemReturnValuesPinDeepNestedLeafUpdates.cs` |
| `dynamodb.update-item-reused-document-value-and-add-to-set-bill-exactly-their-real-growth` | `abd0811` | ported | `DynamoDb/UpdateItemReusedDocumentValueAndAddToSetBillExactlyTheirRealGrowth.cs` |
| `dynamodb.update-item-set-adds-new-list-and-map-attributes` | `8105249` | ported | `DynamoDb/UpdateItemSetAddsNewListAndMapAttributes.cs` |
| `dynamodb.update-item-set-arithmetic-into-a-different-target-attribute` | `abd0811` | ported | `DynamoDb/UpdateItemSetArithmeticIntoADifferentTargetAttribute.cs` |
| `dynamodb.update-item-set-arithmetic-on-stored-binary-attribute-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemSetArithmeticOnStoredBinaryAttributeRejected.cs` |
| `dynamodb.update-item-set-arithmetic-on-string-set-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemSetArithmeticOnStringSetRejected.cs` |
| `dynamodb.update-item-set-arithmetic-onto-null-attribute-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemSetArithmeticOntoNullAttributeRejected.cs` |
| `dynamodb.update-item-set-arithmetic-result-over-38-significant-digits-rejected` | `abd0811` | ported | `DynamoDb/UpdateItemSetArithmeticResultOver38SignificantDigitsRejected.cs` |
| `dynamodb.update-item-set-arithmetic-with-stored-boolean-operand-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemSetArithmeticWithStoredBooleanOperandRejected.cs` |
| `dynamodb.update-item-set-arithmetic-wrong-type-source-into-different-target-rejected` | `abd0811` | ported | `DynamoDb/UpdateItemSetArithmeticWrongTypeSourceIntoDifferentTargetRejected.cs` |
| `dynamodb.update-item-set-decimal-arithmetic-updated-old-new` | `abd0811` | ported | `DynamoDb/UpdateItemSetDecimalArithmeticUpdatedOldNew.cs` |
| `dynamodb.update-item-set-empty-string-set-rejected-top-and-nested` | `4df2823` | ported | `DynamoDb/UpdateItemSetEmptyStringSetRejectedTopAndNested.cs` |
| `dynamodb.update-item-set-expression-name-over-65535-characters-rejected` | `8105249` | ported | `DynamoDb/UpdateItemSetExpressionNameOver65535CharactersRejected.cs` |
| `dynamodb.update-item-set-list-append-add-exceeding-400kb-rejected` | `4df2823` | ported | `DynamoDb/UpdateItemSetListAppendAddExceeding400kbRejected.cs` |
| `dynamodb.update-item-set-list-index-on-missing-item-rejected` | `4df2823` | ported | `DynamoDb/UpdateItemSetListIndexOnMissingItemRejected.cs` |
| `dynamodb.update-item-set-list-preserves-element-order` | `4df2823` | ported | `DynamoDb/UpdateItemSetListPreservesElementOrder.cs` |
| `dynamodb.update-item-set-nested-path-through-string-scalar-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemSetNestedPathThroughStringScalarRejected.cs` |
| `dynamodb.update-item-set-nested-path-through-string-set-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemSetNestedPathThroughStringSetRejected.cs` |
| `dynamodb.update-item-set-null-overwrites-scalar-type-and-creates-new-attribute` | `abd0811` | ported | `DynamoDb/UpdateItemSetNullOverwritesScalarTypeAndCreatesNewAttribute.cs` |
| `dynamodb.update-item-set-operand-through-number-set-index-rejected` | `f50b34c` | ported | `DynamoDb/UpdateItemSetOperandThroughNumberSetIndexRejected.cs` |
| `dynamodb.update-item-set-plus-minus-between-number-paths-reads-pre-update-values` | `5861b92` | ported | `DynamoDb/UpdateItemSetPlusMinusBetweenNumberPathsReadsPreUpdateValues.cs` |
| `dynamodb.update-item-set-plus-minus-on-map-rejected` | `5861b92` | ported | `DynamoDb/UpdateItemSetPlusMinusOnMapRejected.cs` |
| `dynamodb.update-item-set-remove-fixed-action-cost-ceiling` | `4df2823` | ported | `DynamoDb/UpdateItemSetRemoveFixedActionCostCeiling.cs` |
| `dynamodb.update-item-set-size-ceiling-bisected-and-stable` | `4df2823` | ported | `DynamoDb/UpdateItemSetSizeCeilingBisectedAndStable.cs` |
| `dynamodb.update-item-set-ss-sole-empty-string-member-top-and-nested` | `4df2823` | ported | `DynamoDb/UpdateItemSetSsSoleEmptyStringMemberTopAndNested.cs` |
| `dynamodb.update-item-set-through-list-element-into-aliased-map-child` | `abd0811` | ported | `DynamoDb/UpdateItemSetThroughListElementIntoAliasedMapChild.cs` |
| `dynamodb.update-item-set-to-current-value-still-enforces-condition-expression-rejected` | `4df2823` | ported | `DynamoDb/UpdateItemSetToCurrentValueStillEnforcesConditionExpressionRejected.cs` |
| `dynamodb.update-item-set-value-first-operand-order-same-attribute` | `abd0811` | ported | `DynamoDb/UpdateItemSetValueFirstOperandOrderSameAttribute.cs` |
| `dynamodb.update-item-size-ceiling-counts-key-and-untouched-attribute-bytes` | `4df2823` | ported | `DynamoDb/UpdateItemSizeCeilingCountsKeyAndUntouchedAttributeBytes.cs` |
| `dynamodb.update-item-size-condition-caps-list-length-on-append` | `5861b92` | ported | `DynamoDb/UpdateItemSizeConditionCapsListLengthOnAppend.cs` |
| `dynamodb.update-item-size-floor-excludes-short-sort-key` | `abd0811` | ported | `DynamoDb/UpdateItemSizeFloorExcludesShortSortKey.cs` |
| `dynamodb.update-item-size-floor-treats-key-name-and-value-bytes-equally` | `abd0811` | ported | `DynamoDb/UpdateItemSizeFloorTreatsKeyNameAndValueBytesEqually.cs` |
| `dynamodb.update-item-subtraction-list-append-and-nested-path-cost-no-more-than-a-direct-write` | `abd0811` | ported | `DynamoDb/UpdateItemSubtractionListAppendAndNestedPathCostNoMoreThanADirectWrite.cs` |
| `dynamodb.update-item-subtraction-literal-operand-type-mismatch-rejected` | `abd0811` | ported | `DynamoDb/UpdateItemSubtractionLiteralOperandTypeMismatchRejected.cs` |
| `dynamodb.update-item-type-mismatch-on-second-gsi-sort-component-rejected` | `763441b` | ported | `DynamoDb/UpdateItemTypeMismatchOnSecondGsiSortComponentRejected.cs` |
| `dynamodb.update-item-updated-new-includes-unchanged-set-value-and-upsert` | `4df2823` | ported | `DynamoDb/UpdateItemUpdatedNewIncludesUnchangedSetValueAndUpsert.cs` |
| `dynamodb.update-item-updated-new-old-rebuild-nested-leaves-only` | `4df2823` | ported | `DynamoDb/UpdateItemUpdatedNewOldRebuildNestedLeavesOnly.cs` |
| `dynamodb.update-item-upsert-refused-until-new-table-is-active-rejected` | `763441b` | ported | `DynamoDb/UpdateItemUpsertRefusedUntilNewTableIsActiveRejected.cs` |
| `dynamodb.update-item-vector-breaking-index-dimensions-rejected` | `8105249` | ported | `DynamoDb/UpdateItemVectorBreakingIndexDimensionsRejected.cs` |
| `dynamodb.update-item-vector-of-wrong-dimension-count-rejected` | `8105249` | ported | `DynamoDb/UpdateItemVectorOfWrongDimensionCountRejected.cs` |
| `dynamodb.update-item-without-actions-upserts-key-only-item` | `4df2823` | ported | `DynamoDb/UpdateItemWithoutActionsUpsertsKeyOnlyItem.cs` |
| `dynamodb.update-kinesis-destination-on-deleted-table-rejected` | `763441b` | not ported | Kinesis streaming destinations |
| `dynamodb.update-list-append-number-set-as-second-operand-rejected` | `5861b92` | ported | `DynamoDb/UpdateListAppendNumberSetAsSecondOperandRejected.cs` |
| `dynamodb.update-list-append-on-binary-set-rejected` | `5861b92` | ported | `DynamoDb/UpdateListAppendOnBinarySetRejected.cs` |
| `dynamodb.update-list-append-on-boolean-attribute-rejected` | `5861b92` | ported | `DynamoDb/UpdateListAppendOnBooleanAttributeRejected.cs` |
| `dynamodb.update-list-append-on-ghost-attribute-rejected` | `4df2823` | ported | `DynamoDb/UpdateListAppendOnGhostAttributeRejected.cs` |
| `dynamodb.update-list-append-on-map-attribute-rejected` | `5861b92` | ported | `DynamoDb/UpdateListAppendOnMapAttributeRejected.cs` |
| `dynamodb.update-list-append-on-string-attribute-rejected` | `5861b92` | ported | `DynamoDb/UpdateListAppendOnStringAttributeRejected.cs` |
| `dynamodb.update-list-append-over-if-not-exists-keeps-element-types` | `5861b92` | ported | `DynamoDb/UpdateListAppendOverIfNotExistsKeepsElementTypes.cs` |
| `dynamodb.update-list-append-with-binary-operand-rejected` | `5861b92` | ported | `DynamoDb/UpdateListAppendWithBinaryOperandRejected.cs` |
| `dynamodb.update-nested-path-under-null-attribute-rejected` | `5861b92` | ported | `DynamoDb/UpdateNestedPathUnderNullAttributeRejected.cs` |
| `dynamodb.update-remove-add-delete-through-invalid-path-rejected` | `4df2823` | ported | `DynamoDb/UpdateRemoveAddDeleteThroughInvalidPathRejected.cs` |
| `dynamodb.update-remove-add-delete-through-missing-key-under-an-existing-map-rejected` | `abd0811` | ported | `DynamoDb/UpdateRemoveAddDeleteThroughMissingKeyUnderAnExistingMapRejected.cs` |
| `dynamodb.update-remove-add-delete-through-missing-parent-rejected` | `abd0811` | ported | `DynamoDb/UpdateRemoveAddDeleteThroughMissingParentRejected.cs` |
| `dynamodb.update-remove-list-index-of-string-attribute-rejected` | `5861b92` | ported | `DynamoDb/UpdateRemoveListIndexOfStringAttributeRejected.cs` |
| `dynamodb.update-remove-list-index-on-binary-attribute-rejected` | `5861b92` | ported | `DynamoDb/UpdateRemoveListIndexOnBinaryAttributeRejected.cs` |
| `dynamodb.update-remove-nested-list-indexes-shifts-each-list` | `5861b92` | ported | `DynamoDb/UpdateRemoveNestedListIndexesShiftsEachList.cs` |
| `dynamodb.update-remove-through-missing-nested-parent-rejected` | `abd0811` | ported | `DynamoDb/UpdateRemoveThroughMissingNestedParentRejected.cs` |
| `dynamodb.update-return-values` | `4df2823` | ported | `DynamoDb/UpdateReturnValues.cs` |
| `dynamodb.update-return-values-updated-old-and-new-scope` | `4df2823` | ported | `DynamoDb/UpdateReturnValuesUpdatedOldAndNewScope.cs` |
| `dynamodb.update-set-arithmetic-and-list-append-type-mismatch-rejected` | `4df2823` | ported | `DynamoDb/UpdateSetArithmeticAndListAppendTypeMismatchRejected.cs` |
| `dynamodb.update-set-arithmetic-on-list-operand-rejected` | `5861b92` | ported | `DynamoDb/UpdateSetArithmeticOnListOperandRejected.cs` |
| `dynamodb.update-set-arithmetic-on-number-set-rejected` | `5861b92` | ported | `DynamoDb/UpdateSetArithmeticOnNumberSetRejected.cs` |
| `dynamodb.update-set-copies-missing-attribute-rejected` | `abd0811` | ported | `DynamoDb/UpdateSetCopiesMissingAttributeRejected.cs` |
| `dynamodb.update-set-nested-path-under-boolean-rejected` | `5861b92` | ported | `DynamoDb/UpdateSetNestedPathUnderBooleanRejected.cs` |
| `dynamodb.update-set-nested-path-under-stored-binary-rejected` | `5861b92` | ported | `DynamoDb/UpdateSetNestedPathUnderStoredBinaryRejected.cs` |
| `dynamodb.update-set-nested-path-under-stored-number-rejected` | `5861b92` | ported | `DynamoDb/UpdateSetNestedPathUnderStoredNumberRejected.cs` |
| `dynamodb.update-set-replaces-the-existing-value-without-merging` | `4df2823` | ported | `DynamoDb/UpdateSetReplacesTheExistingValueWithoutMerging.cs` |
| `dynamodb.update-set-source-path-through-stored-binary-rejected` | `f50b34c` | ported | `DynamoDb/UpdateSetSourcePathThroughStoredBinaryRejected.cs` |
| `dynamodb.update-set-through-missing-intermediate-map-rejected` | `4df2823` | ported | `DynamoDb/UpdateSetThroughMissingIntermediateMapRejected.cs` |
| `dynamodb.update-set-through-missing-map-path-rejected` | `4df2823` | ported | `DynamoDb/UpdateSetThroughMissingMapPathRejected.cs` |
| `dynamodb.update-set-through-scalar-parent-and-scalar-list-element-child-rejected` | `abd0811` | ported | `DynamoDb/UpdateSetThroughScalarParentAndScalarListElementChildRejected.cs` |
| `dynamodb.update-table-billing-mode-pay-per-request-no-op-accepted` | `4df2823` | ported | `DynamoDb/UpdateTableBillingModePayPerRequestNoOpAccepted.cs` |
| `dynamodb.update-table-billing-mode-provisioned-same-value-rejected` | `4df2823` | ported | `DynamoDb/UpdateTableBillingModeProvisionedSameValueRejected.cs` |
| `dynamodb.update-table-billing-mode-transitions-updating-to-active` | `4df2823` | ported | `DynamoDb/UpdateTableBillingModeTransitionsUpdatingToActive.cs` |
| `dynamodb.update-table-by-arn-after-delete-rejected` | `5861b92` | ported | `DynamoDb/UpdateTableByArnAfterDeleteRejected.cs` |
| `dynamodb.update-table-creates-at-most-one-index-per-call` | `4df2823` | ported | `DynamoDb/UpdateTableCreatesAtMostOneIndexPerCall.cs` |
| `dynamodb.update-table-decrease-after-increase-records-number-of-decreases-today` | `4df2823` | ported | `DynamoDb/UpdateTableDecreaseAfterIncreaseRecordsNumberOfDecreasesToday.cs` |
| `dynamodb.update-table-delete-of-an-absent-gsi-rejected` | `4df2823` | ported | `DynamoDb/UpdateTableDeleteOfAnAbsentGsiRejected.cs` |
| `dynamodb.update-table-duplicate-and-bulk-gsi-delete-rejected` | `4df2823` | ported | `DynamoDb/UpdateTableDuplicateAndBulkGsiDeleteRejected.cs` |
| `dynamodb.update-table-enabled-with-overrides-on-regional-table-rejected` | `8105249` | ported | `DynamoDb/UpdateTableEnabledWithOverridesOnRegionalTableRejected.cs` |
| `dynamodb.update-table-exceeds-limit-rejected` | `4df2823` | ported | `DynamoDb/UpdateTableExceedsLimitRejected.cs` |
| `dynamodb.update-table-gsi-add-drops-unused-attribute-definition-in-the-response` | `abd0811` | ported | `DynamoDb/UpdateTableGsiAddDropsUnusedAttributeDefinitionInTheResponse.cs` |
| `dynamodb.update-table-gsi-add-duplicate-attribute-name-in-attribute-definitions-rejected` | `abd0811` | ported | `DynamoDb/UpdateTableGsiAddDuplicateAttributeNameInAttributeDefinitionsRejected.cs` |
| `dynamodb.update-table-gsi-attribute-definitions-track-live-keys` | `4df2823` | ported | `DynamoDb/UpdateTableGsiAttributeDefinitionsTrackLiveKeys.cs` |
| `dynamodb.update-table-gsi-create-zero-write-capacity-rejected` | `5861b92` | ported | `DynamoDb/UpdateTableGsiCreateZeroWriteCapacityRejected.cs` |
| `dynamodb.update-table-gsi-delete-index-name-length-rejected` | `5861b92` | ported | `DynamoDb/UpdateTableGsiDeleteIndexNameLengthRejected.cs` |
| `dynamodb.update-table-gsi-delete-targeting-lsi-name-rejected` | `4df2823` | ported | `DynamoDb/UpdateTableGsiDeleteTargetingLsiNameRejected.cs` |
| `dynamodb.update-table-gsi-key-attribute-name-length-bounds-rejected` | `f50b34c` | ported | `DynamoDb/UpdateTableGsiKeyAttributeNameLengthBoundsRejected.cs` |
| `dynamodb.update-table-gsi-read-capacity-below-one-rejected` | `5861b92` | ported | `DynamoDb/UpdateTableGsiReadCapacityBelowOneRejected.cs` |
| `dynamodb.update-table-gsi-throughput-equal-to-current-rejected` | `f50b34c` | ported | `DynamoDb/UpdateTableGsiThroughputEqualToCurrentRejected.cs` |
| `dynamodb.update-table-gsi-update-absent-index-or-table-rejected` | `abd0811` | ported | `DynamoDb/UpdateTableGsiUpdateAbsentIndexOrTableRejected.cs` |
| `dynamodb.update-table-gsi-update-index-name-off-pattern-rejected` | `5861b92` | ported | `DynamoDb/UpdateTableGsiUpdateIndexNameOffPatternRejected.cs` |
| `dynamodb.update-table-gsi-update-index-name-over-255-characters-rejected` | `5861b92` | ported | `DynamoDb/UpdateTableGsiUpdateIndexNameOver255CharactersRejected.cs` |
| `dynamodb.update-table-gsi-update-shape-validation-precedes-table-lookup-rejected` | `abd0811` | ported | `DynamoDb/UpdateTableGsiUpdateShapeValidationPrecedesTableLookupRejected.cs` |
| `dynamodb.update-table-misspelled-stream-view-type-rejected-and-enables-no-stream` | `5861b92` | ported | `DynamoDb/UpdateTableMisspelledStreamViewTypeRejectedAndEnablesNoStream.cs` |
| `dynamodb.update-table-new-gsi-name-length-bounds-rejected` | `5861b92` | ported | `DynamoDb/UpdateTableNewGsiNameLengthBoundsRejected.cs` |
| `dynamodb.update-table-on-a-missing-table-is-resource-not-found` | `4df2823` | ported | `DynamoDb/UpdateTableOnAMissingTableIsResourceNotFound.cs` |
| `dynamodb.update-table-on-demand-ceiling-below-minus-one-rejected` | `8105249` | ported | `DynamoDb/UpdateTableOnDemandCeilingBelowMinusOneRejected.cs` |
| `dynamodb.update-table-refuses-to-enable-a-stream-without-a-view-type` | `5861b92` | ported | `DynamoDb/UpdateTableRefusesToEnableAStreamWithoutAViewType.cs` |
| `dynamodb.update-table-rejected-while-a-prior-throughput-change-is-still-applying` | `4df2823` | ported | `DynamoDb/UpdateTableRejectedWhileAPriorThroughputChangeIsStillApplying.cs` |
| `dynamodb.update-table-rejects-a-duplicate-index-name` | `4df2823` | ported | `DynamoDb/UpdateTableRejectsADuplicateIndexName.cs` |
| `dynamodb.update-table-sets-and-clears-the-on-demand-read-ceiling` | `4df2823` | ported | `DynamoDb/UpdateTableSetsAndClearsTheOnDemandReadCeiling.cs` |
| `dynamodb.update-table-six-gsi-deletes-of-absent-indexes-limit-exceeded-rejected` | `abd0811` | ported | `DynamoDb/UpdateTableSixGsiDeletesOfAbsentIndexesLimitExceededRejected.cs` |
| `dynamodb.update-table-sse-nonexistent-cmk-rejected` | `abd0811` | not ported | KMS keys |
| `dynamodb.update-table-sse-switches-owned-managed-customer-key` | `abd0811` | not ported | KMS keys |
| `dynamodb.update-table-throughput-on-on-demand-table-and-zero-capacity-rejected` | `4df2823` | ported | `DynamoDb/UpdateTableThroughputOnOnDemandTableAndZeroCapacityRejected.cs` |
| `dynamodb.update-table-vector-attribute-name-over-255-rejected` | `5861b92` | ported | `DynamoDb/UpdateTableVectorAttributeNameOver255Rejected.cs` |
| `dynamodb.update-table-vector-index-create-name-off-pattern-rejected` | `5861b92` | ported | `DynamoDb/UpdateTableVectorIndexCreateNameOffPatternRejected.cs` |
| `dynamodb.update-table-vector-index-empty-search-schema-rejected` | `5861b92` | ported | `DynamoDb/UpdateTableVectorIndexEmptySearchSchemaRejected.cs` |
| `dynamodb.update-table-vector-index-include-attribute-count-out-of-bounds-rejected` | `5861b92` | ported | `DynamoDb/UpdateTableVectorIndexIncludeAttributeCountOutOfBoundsRejected.cs` |
| `dynamodb.update-table-vector-index-requires-pay-per-request` | `4df2823` | ported | `DynamoDb/UpdateTableVectorIndexRequiresPayPerRequest.cs` |
| `dynamodb.update-table-vector-index-search-schema-range-type-rejected` | `5861b92` | ported | `DynamoDb/UpdateTableVectorIndexSearchSchemaRangeTypeRejected.cs` |
| `dynamodb.update-table-vector-index-unknown-distance-function-rejected` | `5861b92` | ported | `DynamoDb/UpdateTableVectorIndexUnknownDistanceFunctionRejected.cs` |
| `dynamodb.update-table-vector-index-zero-dimensions-rejected` | `5861b92` | ported | `DynamoDb/UpdateTableVectorIndexZeroDimensionsRejected.cs` |
| `dynamodb.update-through-bracket-index-on-non-list-rejected` | `abd0811` | ported | `DynamoDb/UpdateThroughBracketIndexOnNonListRejected.cs` |
| `dynamodb.update-ttl-attribute-name-exceeding-max-length-rejected` | `4df2823` | ported | `DynamoDb/UpdateTtlAttributeNameExceedingMaxLengthRejected.cs` |
| `dynamodb.update-ttl-empty-attribute-name-rejected` | `5861b92` | ported | `DynamoDb/UpdateTtlEmptyAttributeNameRejected.cs` |
| `dynamodb.update-ttl-invalid-attribute` | `4df2823` | ported | `DynamoDb/UpdateTtlInvalidAttribute.cs` |
| `dynamodb.validation-before-table-lookup-deleteitem-and-getitem-rejected` | `abd0811` | ported | `DynamoDb/ValidationBeforeTableLookupDeleteitemAndGetitemRejected.cs` |
| `dynamodb.validation-messages-are-customer-intelligible` | `4df2823` | ported | `DynamoDb/ValidationMessagesAreCustomerIntelligible.cs` |
| `dynamodb.validation-messages-name-the-concept-without-implementation-leakage` | `4df2823` | ported | `DynamoDb/ValidationMessagesNameTheConceptWithoutImplementationLeakage.cs` |
| `dynamodb.vector-capacity-sized-by-dimension-count-not-number-width` | `4df2823` | ported | `DynamoDb/VectorCapacitySizedByDimensionCountNotNumberWidth.cs` |
| `dynamodb.vector-index-4096-dimensions-and-hash-inline-filter-search-schema-described-back` | `4df2823` | ported | `DynamoDb/VectorIndex4096DimensionsAndHashInlineFilterSearchSchemaDescribedBack.cs` |
| `dynamodb.vector-index-creating-blocks-other-index-but-accepts-self-delete` | `4df2823` | ported | `DynamoDb/VectorIndexCreatingBlocksOtherIndexButAcceptsSelfDelete.cs` |
| `dynamodb.vector-index-creating-blocks-table-and-index-delete` | `4df2823` | ported | `DynamoDb/VectorIndexCreatingBlocksTableAndIndexDelete.cs` |
| `dynamodb.vector-index-inline-filter-limit-eighteen-served-nineteen-rejected` | `8105249` | ported | `DynamoDb/VectorIndexInlineFilterLimitEighteenServedNineteenRejected.cs` |
| `dynamodb.vector-index-query-and-scan-rejected` | `4df2823` | ported | `DynamoDb/VectorIndexQueryAndScanRejected.cs` |
| `dynamodb.vector-index-unlisted-distance-function-rejected` | `5861b92` | ported | `DynamoDb/VectorIndexUnlistedDistanceFunctionRejected.cs` |
| `dynamodb.vector-item-size-gate-counts-stored-number-bytes` | `4df2823` | ported | `DynamoDb/VectorItemSizeGateCountsStoredNumberBytes.cs` |
| `dynamodb.vector-write-request-bytes-floor-and-per-dimension-cost` | `4df2823` | ported | `DynamoDb/VectorWriteRequestBytesFloorAndPerDimensionCost.cs` |
| `dynamodb.vector-write-request-bytes-name-and-projection-terms` | `4df2823` | ported | `DynamoDb/VectorWriteRequestBytesNameAndProjectionTerms.cs` |
| `dynamodb.vvd-cli-created-table-serves-put-and-get` | `5861b92` | ported | `DynamoDb/VvdCliCreatedTableServesPutAndGet.cs` |
| `dynamodb.vvd-duplicate-table-name-rejected` | `5861b92` | ported | `DynamoDb/VvdDuplicateTableNameRejected.cs` |
| `dynamodb.vvd-key-schema-attribute-without-definition-rejected` | `5861b92` | ported | `DynamoDb/VvdKeySchemaAttributeWithoutDefinitionRejected.cs` |
| `dynamodb.vvd-on-demand-table-with-provisioned-throughput-rejected` | `5861b92` | ported | `DynamoDb/VvdOnDemandTableWithProvisionedThroughputRejected.cs` |
| `dynamodb.vvd-pk-sk-on-demand-table-round-trip` | `5861b92` | ported | `DynamoDb/VvdPkSkOnDemandTableRoundTrip.cs` |
| `dynamodb.vvd-put-attribute-not-exists-rejects-existing-composite-key` | `5861b92` | ported | `DynamoDb/VvdPutAttributeNotExistsRejectsExistingCompositeKey.cs` |
| `dynamodb.vvd-second-hash-key-element-rejected` | `5861b92` | ported | `DynamoDb/VvdSecondHashKeyElementRejected.cs` |
| `dynamodb.write-capacity-counts-list-and-map-element-overhead` | `4df2823` | ported | `DynamoDb/WriteCapacityCountsListAndMapElementOverhead.cs` |
| `dynamodb.write-capacity-per-gsi-counts-index-inserts-removals-and-projected-size` | `4df2823` | ported | `DynamoDb/WriteCapacityPerGsiCountsIndexInsertsRemovalsAndProjectedSize.cs` |
| `dynamodb.write-condition-parenthesized-forms-evaluate-like-unparenthesized` | `4df2823` | ported | `DynamoDb/WriteConditionParenthesizedFormsEvaluateLikeUnparenthesized.cs` |
| `dynamodb.write-conditional-operator-needs-two-expected-conditions-rejected` | `4df2823` | ported | `DynamoDb/WriteConditionalOperatorNeedsTwoExpectedConditionsRejected.cs` |
| `dynamodb.x-amz-crc32-matches-body-on-success-and-error` | `4df2823` | ported | `DynamoDb/XAmzCrc32MatchesBodyOnSuccessAndError.cs` |
| `dynamodb.zero-at-exponent-boundary-rejected-one-step-past-range` | `4df2823` | ported | `DynamoDb/ZeroAtExponentBoundaryRejectedOneStepPastRange.cs` |
| `dynamodb.zero-with-out-of-range-exponent-rejected` | `4df2823` | ported | `DynamoDb/ZeroWithOutOfRangeExponentRejected.cs` |

## behavioral/dynamodbstreams

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `dynamodbstreams.at-timestamp-before-trim-horizon-reads-from-oldest-record` | `f50b34c` | ported | `DynamoDbStreams/AtTimestampBeforeTrimHorizonReadsFromOldestRecord.cs` |
| `dynamodbstreams.at-timestamp-iterator-without-timestamp-rejected` | `f50b34c` | ported | `DynamoDbStreams/AtTimestampIteratorWithoutTimestampRejected.cs` |
| `dynamodbstreams.closed-shard-get-records-ends-with-a-null-next-shard-iterator` | `4df2823` | ported | `DynamoDbStreams/ClosedShardGetRecordsEndsWithANullNextShardIterator.cs` |
| `dynamodbstreams.concurrent-writes-each-appear-exactly-once` | `4df2823` | ported | `DynamoDbStreams/ConcurrentWritesEachAppearExactlyOnce.cs` |
| `dynamodbstreams.deleted-table-stream-stays-readable-with-every-shard-closed` | `f50b34c` | ported | `DynamoDbStreams/DeletedTableStreamStaysReadableWithEveryShardClosed.cs` |
| `dynamodbstreams.describe-stream-shard-pagination-covers-all-shards` | `4df2823` | ported | `DynamoDbStreams/DescribeStreamShardPaginationCoversAllShards.cs` |
| `dynamodbstreams.disable-closes-shards-and-reenable-mints-new-stream` | `4df2823` | ported | `DynamoDbStreams/DisableClosesShardsAndReenableMintsNewStream.cs` |
| `dynamodbstreams.foreign-sequence-number-rejected` | `4df2823` | ported | `DynamoDbStreams/ForeignSequenceNumberRejected.cs` |
| `dynamodbstreams.get-records-limit-pages-one-shard-without-gaps-or-repeats` | `4df2823` | ported | `DynamoDbStreams/GetRecordsLimitPagesOneShardWithoutGapsOrRepeats.cs` |
| `dynamodbstreams.get-records-page-never-exceeds-one-megabyte` | `f50b34c` | ported | `DynamoDbStreams/GetRecordsPageNeverExceedsOneMegabyte.cs` |
| `dynamodbstreams.iterator-types-select-expected-records` | `4df2823` | ported | `DynamoDbStreams/IteratorTypesSelectExpectedRecords.cs` |
| `dynamodbstreams.keys-only-view-omits-both-images` | `4df2823` | ported | `DynamoDbStreams/KeysOnlyViewOmitsBothImages.cs` |
| `dynamodbstreams.list-streams-limit-over-100-rejected` | `4df2823` | ported | `DynamoDbStreams/ListStreamsLimitOver100Rejected.cs` |
| `dynamodbstreams.list-streams-unfiltered-includes-new-table-stream` | `4df2823` | ported | `DynamoDbStreams/ListStreamsUnfilteredIncludesNewTableStream.cs` |
| `dynamodbstreams.live-shard-id-under-another-stream-rejected` | `5861b92` | ported | `DynamoDbStreams/LiveShardIdUnderAnotherStreamRejected.cs` |
| `dynamodbstreams.malformed-shard-iterator-rejected` | `4df2823` | ported | `DynamoDbStreams/MalformedShardIteratorRejected.cs` |
| `dynamodbstreams.new-image-view-omits-old-image` | `4df2823` | ported | `DynamoDbStreams/NewImageViewOmitsOldImage.cs` |
| `dynamodbstreams.nonexistent-stream-arn-rejected` | `4df2823` | ported | `DynamoDbStreams/NonexistentStreamArnRejected.cs` |
| `dynamodbstreams.old-image-view-omits-new-image` | `4df2823` | ported | `DynamoDbStreams/OldImageViewOmitsNewImage.cs` |
| `dynamodbstreams.open-shard-has-no-ending-sequence-number-and-takes-later-writes` | `f50b34c` | ported | `DynamoDbStreams/OpenShardHasNoEndingSequenceNumberAndTakesLaterWrites.cs` |
| `dynamodbstreams.put-item-failing-its-condition-rejected-without-a-stream-record` | `5861b92` | ported | `DynamoDbStreams/PutItemFailingItsConditionRejectedWithoutAStreamRecord.cs` |
| `dynamodbstreams.sequence-number-below-shard-start-reads-from-first-record` | `5861b92` | ported | `DynamoDbStreams/SequenceNumberBelowShardStartReadsFromFirstRecord.cs` |
| `dynamodbstreams.sequence-number-with-positional-iterator-type-rejected` | `f50b34c` | ported | `DynamoDbStreams/SequenceNumberWithPositionalIteratorTypeRejected.cs` |
| `dynamodbstreams.shard-record-order-matches-write-order` | `4df2823` | ported | `DynamoDbStreams/ShardRecordOrderMatchesWriteOrder.cs` |
| `dynamodbstreams.stream-record-creation-time-tracks-the-live-clock` | `4df2823` | ported | `DynamoDbStreams/StreamRecordCreationTimeTracksTheLiveClock.cs` |
| `dynamodbstreams.unchanged-update-and-identical-put-write-no-stream-record` | `5861b92` | ported | `DynamoDbStreams/UnchangedUpdateAndIdenticalPutWriteNoStreamRecord.cs` |
| `dynamodbstreams.writes-while-stream-disabled-reach-neither-old-nor-new-stream` | `5861b92` | ported | `DynamoDbStreams/WritesWhileStreamDisabledReachNeitherOldNorNewStream.cs` |

## behavioral/dynamodb__dynamodbstreams

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `dynamodb__dynamodbstreams.bulk-put-items-record-failing-its-condition-writes-no-stream-record` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb__dynamodbstreams.bulk-put-items-writes-reach-the-stream-as-insert-and-modify-records` | `f50b34c` | not ported | S3 (exports and imports) |
| `dynamodb__dynamodbstreams.failed-conditional-write-leaves-no-stream-record-while-a-later-success-does` | `abd0811` | ported | `DynamoDbDynamoDbStreams/FailedConditionalWriteLeavesNoStreamRecordWhileALaterSuccessDoes.cs` |

## behavioral/eventbridgev2

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `eventbridgev2.create-event-bus-name-collision-different-token-rejected` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2.create-event-bus-same-client-token-is-idempotent` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2.create-subscriber-client-token-replay-idempotent-and-mismatch-rejected` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2.deduplication-id-publishes-again-after-window-elapses` | `5861b92` | not ported | EventBridge v2 |
| `eventbridgev2.delete-event-bus-blocked-by-event-source-until-revoked` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2.delete-event-bus-with-subscriber-rejected-until-removed` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2.event-bus-create-describe-list-delete-lifecycle` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2.event-bus-tags-do-not-propagate-to-subscribers-or-event-sources` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2.event-source-lifecycle-against-active-bus` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2.jsonata-transformer-expression-over-8192-characters-rejected` | `5861b92` | not ported | EventBridge v2 |
| `eventbridgev2.point-in-time-starting-point-outside-allowed-range-rejected` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2.put-events-partial-failure-reports-per-entry-error` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2.recreated-event-bus-same-name-gets-new-identifier` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2.resource-policy-conflicting-revision-rejected` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2.resource-policy-put-get-list-round-trip` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2.revoke-resource-marks-subscriber-terminal-and-outlives-bus-deletion` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2.subscriber-filters-over-combined-size-rejected` | `5861b92` | not ported | EventBridge v2 |
| `eventbridgev2.subscriber-name-collision-on-same-bus-rejected-but-allowed-on-another` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2.subscriber-put-events-delivers-to-sqs` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2.tag-resource-and-list-tags-round-trip` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2.universal-target-jsonata-input-over-262144-characters-rejected` | `5861b92` | not ported | EventBridge v2 |

## behavioral/eventbridgev2__iam__sns__sqs

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `eventbridgev2__iam__sns__sqs.role-without-sns-publish-dead-letters-and-topic-receives-nothing` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2__iam__sns__sqs.sns-topic-target-publishes-one-event-per-message` | `4df2823` | not ported | EventBridge v2 |

## behavioral/eventbridgev2__iam__sqs

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `eventbridgev2__iam__sqs.dead-letter-record-names-access-denied-when-role-cannot-reach-target` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2__iam__sqs.detail-pattern-matches-put-events-envelope-not-raw-payload` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2__iam__sqs.event-bus-target-forwards-as-new-event-with-evaluated-metadata` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2__iam__sqs.fifo-subscriber-delivers-event-group-in-publish-order` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2__iam__sqs.horizon-subscriber-replays-retained-events-marked-replay` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2__iam__sqs.jsonata-transformer-reads-octet-stream-data-as-base64` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2__iam__sqs.jsonata-transformer-string-unquoted-and-object-serialized` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2__iam__sqs.put-events-before-bus-active-refused-or-published-and-replay-shows-which` | `5861b92` | not ported | EventBridge v2 |
| `eventbridgev2__iam__sqs.put-events-content-based-deduplication-suppresses-resend` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2__iam__sqs.put-events-envelope-carries-resources-time-and-region` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2__iam__sqs.put-events-explicit-deduplication-id-suppresses-repeat` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2__iam__sqs.put-events-one-entry-failing-source-condition-denies-whole-request-rejected` | `8105249` | not ported | EventBridge v2 |
| `eventbridgev2__iam__sqs.put-events-reserved-aws-source-refused-and-never-delivered` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2__iam__sqs.put-raw-events-invalid-json-and-open-format-refused-per-entry` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2__iam__sqs.raw-transformer-delivers-payload-as-sent-and-bytes-as-base64` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2__iam__sqs.sequence-numbers-increase-with-ingestion-and-match-delivery` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2__iam__sqs.sqs-message-attributes-evaluate-jsonata-and-keep-binary-literal` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2__iam__sqs.subscriber-filters-combine-with-and-across-scopes` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2__iam__sqs.subscriber-on-failure-configuration-writes-dead-letter-record-to-sqs` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2__iam__sqs.system-metadata-content-type-filter-routes-by-content-type` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2__iam__sqs.update-subscriber-replaces-filter-configuration-whole` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2__iam__sqs.update-subscriber-transformer-applies-to-later-events` | `4df2823` | not ported | EventBridge v2 |
| `eventbridgev2__iam__sqs.with-metadata-transformer-delivers-full-event-with-string-system-metadata` | `4df2823` | not ported | EventBridge v2 |

## behavioral/events

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `events.activate-deactivate-event-source-state-transition` | `4df2823` | ported | `Events/ActivateDeactivateEventSourceStateTransition.cs` |
| `events.activate-event-source-nonexistent-not-found` | `4df2823` | ported | `Events/ActivateEventSourceNonexistentNotFound.cs` |
| `events.anything-but-excludes-only-values-of-its-operand-type` | `5861b92` | known gap: EmulatorBudget | `Events/AnythingButExcludesOnlyValuesOfItsOperandType.cs` |
| `events.anything-but-list-rule-withholds-excluded-values-all-excluded-arrays-and-absent-fields` | `5861b92` | ported | `Events/AnythingButListRuleWithholdsExcludedValuesAllExcludedArraysAndAbsentFields.cs` |
| `events.anything-but-prefix-list-withholds-every-value-under-a-listed-prefix` | `f50b34c` | ported | `Events/AnythingButPrefixListWithholdsEveryValueUnderAListedPrefix.cs` |
| `events.anything-but-prefix-never-compares-number-digits-with-the-operand` | `8105249` | ported | `Events/AnythingButPrefixNeverComparesNumberDigitsWithTheOperand.cs` |
| `events.anything-but-prefix-rule-delivers-each-value-that-escapes-the-prefix` | `f50b34c` | ported | `Events/AnythingButPrefixRuleDeliversEachValueThatEscapesThePrefix.cs` |
| `events.anything-but-prefix-suffix-and-wildcard-lists-withhold-values-any-listed-operand-covers` | `f50b34c` | ported | `Events/AnythingButPrefixSuffixAndWildcardListsWithholdValuesAnyListedOperandCovers.cs` |
| `events.anything-but-prefix-withholds-prefixed-values-fully-prefixed-arrays-empty-arrays-and-absence` | `f50b34c` | ported | `Events/AnythingButPrefixWithholdsPrefixedValuesFullyPrefixedArraysEmptyArraysAndAbsence.cs` |
| `events.anything-but-suffix-admits-numbers-null-and-booleans-but-not-empty-arrays-objects-or-absence` | `f50b34c` | ported | `Events/AnythingButSuffixAdmitsNumbersNullAndBooleansButNotEmptyArraysObjectsOrAbsence.cs` |
| `events.anything-but-suffix-list-rule-withholds-values-ending-in-any-listed-suffix` | `f50b34c` | ported | `Events/AnythingButSuffixListRuleWithholdsValuesEndingInAnyListedSuffix.cs` |
| `events.anything-but-suffix-never-compares-number-digits-with-the-operand` | `8105249` | ported | `Events/AnythingButSuffixNeverComparesNumberDigitsWithTheOperand.cs` |
| `events.anything-but-suffix-rule-delivers-strings-not-ending-in-the-suffix-and-withholds-those-that-do` | `f50b34c` | ported | `Events/AnythingButSuffixRuleDeliversStringsNotEndingInTheSuffixAndWithholdsThoseThatDo.cs` |
| `events.anything-but-wildcard-list-delivers-each-value-no-glob-spans` | `f50b34c` | ported | `Events/AnythingButWildcardListDeliversEachValueNoGlobSpans.cs` |
| `events.anything-but-wildcard-rule-withholds-events-whose-path-every-glob-spans` | `f50b34c` | ported | `Events/AnythingButWildcardRuleWithholdsEventsWhosePathEveryGlobSpans.cs` |
| `events.api-destination-4xx-dead-letters-without-retry-while-5xx-is-retried-until-its-retry-attempts-are-used-up` | `4df2823` | ported | `Events/ApiDestination4xxDeadLettersWithoutRetryWhile5xxIsRetriedUntilItsRetryAttemptsAreUsedUp.cs` |
| `events.api-destination-api-key-connection-adds-its-key-and-parameters-and-its-values-win-over-the-targets` | `4df2823` | ported | `Events/ApiDestinationApiKeyConnectionAddsItsKeyAndParametersAndItsValuesWinOverTheTargets.cs` |
| `events.api-destination-basic-connection-sends-the-basic-authorization-header-with-the-destinations-method-and-the-bare-envelope` | `4df2823` | ported | `Events/ApiDestinationBasicConnectionSendsTheBasicAuthorizationHeaderWithTheDestinationsMethodAndTheBareEnvelope.cs` |
| `events.api-destination-invocation-rate-limit-maximum-is-enforced` | `4df2823` | ported | `Events/ApiDestinationInvocationRateLimitMaximumIsEnforced.cs` |
| `events.api-destination-lifecycle` | `4df2823` | ported | `Events/ApiDestinationLifecycle.cs` |
| `events.api-destination-oauth-connection-fetches-a-client-credentials-token-and-sends-it-as-the-bearer-header` | `4df2823` | ported | `Events/ApiDestinationOauthConnectionFetchesAClientCredentialsTokenAndSendsItAsTheBearerHeader.cs` |
| `events.api-destination-rate-limit-defers-a-burst-it-cannot-absorb-and-still-delivers-every-event` | `4df2823` | ported | `Events/ApiDestinationRateLimitDefersABurstItCannotAbsorbAndStillDeliversEveryEvent.cs` |
| `events.api-destination-state-follows-connection-deauthorize-and-reauthorize` | `4df2823` | ported | `Events/ApiDestinationStateFollowsConnectionDeauthorizeAndReauthorize.cs` |
| `events.archive-managed-rule-refuses-customer-writes-and-survives-them` | `4df2823` | ported | `Events/ArchiveManagedRuleRefusesCustomerWritesAndSurvivesThem.cs` |
| `events.batch-and-redshift-target-parameter-violations-rejected-and-store-no-target` | `f50b34c` | ported | `Events/BatchAndRedshiftTargetParameterViolationsRejectedAndStoreNoTarget.cs` |
| `events.bus-policy-role-statement-admits-put-events-but-account-statement-leaves-bare-role-denied` | `4df2823` | ported | `Events/BusPolicyRoleStatementAdmitsPutEventsButAccountStatementLeavesBareRoleDenied.cs` |
| `events.bus-target-without-role-arn-rejected-in-both-regions-and-the-rule-keeps-its-targets` | `4df2823` | ported | `Events/BusTargetWithoutRoleArnRejectedInBothRegionsAndTheRuleKeepsItsTargets.cs` |
| `events.cancel-replay-in-flight-reaches-cancelled-and-stays-terminal` | `4df2823` | ported | `Events/CancelReplayInFlightReachesCancelledAndStaysTerminal.cs` |
| `events.cancel-replay-on-a-name-never-created-is-rejected` | `abd0811` | ported | `Events/CancelReplayOnANameNeverCreatedIsRejected.cs` |
| `events.cidr-ipv6-block-delivers-every-textual-form-of-an-address-inside-it` | `5861b92` | ported | `Events/CidrIpv6BlockDeliversEveryTextualFormOfAnAddressInsideIt.cs` |
| `events.cidr-operand-that-is-not-a-string-rejected-and-no-rule-created` | `f50b34c` | ported | `Events/CidrOperandThatIsNotAStringRejectedAndNoRuleCreated.cs` |
| `events.cmk-encrypted-bus-delivers-put-events-to-sqs-target` | `abd0811` | not ported | KMS keys |
| `events.cmk-without-events-grant-rejected-on-create-and-update` | `abd0811` | not ported | KMS keys |
| `events.concurrent-activate-event-source-conflict-detected` | `4df2823` | ported | `Events/ConcurrentActivateEventSourceConflictDetected.cs` |
| `events.concurrent-put-events-unique-event-ids` | `4df2823` | ported | `Events/ConcurrentPutEventsUniqueEventIds.cs` |
| `events.concurrent-update-endpoint-conflict-detected` | `4df2823` | ported | `Events/ConcurrentUpdateEndpointConflictDetected.cs` |
| `events.concurrent-update-event-bus-conflict-detected` | `4df2823` | ported | `Events/ConcurrentUpdateEventBusConflictDetected.cs` |
| `events.create-api-destination-accepts-non-url-endpoint` | `4df2823` | ported | `Events/CreateApiDestinationAcceptsNonUrlEndpoint.cs` |
| `events.create-api-destination-invalid-endpoint-pattern-rejected` | `4df2823` | ported | `Events/CreateApiDestinationInvalidEndpointPatternRejected.cs` |
| `events.create-api-destination-requires-existing-connection` | `4df2823` | ported | `Events/CreateApiDestinationRequiresExistingConnection.cs` |
| `events.create-archive-and-describe` | `4df2823` | ported | `Events/CreateArchiveAndDescribe.cs` |
| `events.create-archive-anything-but-ignore-case-list-with-a-number-rejected-and-no-archive-created` | `abd0811` | ported | `Events/CreateArchiveAnythingButIgnoreCaseListWithANumberRejectedAndNoArchiveCreated.cs` |
| `events.create-archive-duplicate-fails` | `4df2823` | ported | `Events/CreateArchiveDuplicateFails.cs` |
| `events.create-archive-nonexistent-bus-fails` | `4df2823` | ported | `Events/CreateArchiveNonexistentBusFails.cs` |
| `events.create-connection-missing-auth-parameters-rejected` | `4df2823` | ported | `Events/CreateConnectionMissingAuthParametersRejected.cs` |
| `events.create-connection-state-transition` | `4df2823` | ported | `Events/CreateConnectionStateTransition.cs` |
| `events.create-duplicate-event-bus-fails` | `4df2823` | ported | `Events/CreateDuplicateEventBusFails.cs` |
| `events.create-endpoint-duplicate-name-blocked` | `4df2823` | ported | `Events/CreateEndpointDuplicateNameBlocked.cs` |
| `events.create-endpoint-malformed-routing-config-rejected` | `4df2823` | ported | `Events/CreateEndpointMalformedRoutingConfigRejected.cs` |
| `events.create-event-bus-basic` | `4df2823` | ported | `Events/CreateEventBusBasic.cs` |
| `events.create-event-bus-kms-key-identifier-outside-pattern-rejected` | `f50b34c` | not ported | KMS keys |
| `events.create-event-bus-log-config-include-detail-outside-enum-rejected` | `5861b92` | ported | `Events/CreateEventBusLogConfigIncludeDetailOutsideEnumRejected.cs` |
| `events.create-event-bus-name-outside-character-pattern-rejected` | `5861b92` | ported | `Events/CreateEventBusNameOutsideCharacterPatternRejected.cs` |
| `events.create-event-bus-reserved-and-malformed-names-rejected` | `4df2823` | ported | `Events/CreateEventBusReservedAndMalformedNamesRejected.cs` |
| `events.create-event-bus-tag-key-of-129-characters-rejected` | `5861b92` | ported | `Events/CreateEventBusTagKeyOf129CharactersRejected.cs` |
| `events.create-event-bus-tag-value-over-256-chars-rejected` | `5861b92` | ported | `Events/CreateEventBusTagValueOver256CharsRejected.cs` |
| `events.cross-region-bus-target-delivers-to-the-other-regions-rules-with-the-source-region-and-a-new-event-id` | `4df2823` | ported | `Events/CrossRegionBusTargetDeliversToTheOtherRegionsRulesWithTheSourceRegionAndANewEventId.cs` |
| `events.custom-bus-addressed-by-arn-is-the-same-bus-as-by-name` | `4df2823` | ported | `Events/CustomBusAddressedByArnIsTheSameBusAsByName.cs` |
| `events.custom-bus-put-events-routes-each-batch-entry-by-its-detail-content` | `4df2823` | ported | `Events/CustomBusPutEventsRoutesEachBatchEntryByItsDetailContent.cs` |
| `events.custom-bus-rule-calls-without-event-bus-name-not-found` | `4df2823` | ported | `Events/CustomBusRuleCallsWithoutEventBusNameNotFound.cs` |
| `events.deactivate-event-source-nonexistent-not-found` | `4df2823` | ported | `Events/DeactivateEventSourceNonexistentNotFound.cs` |
| `events.deauthorize-connection-on-a-name-never-created-is-rejected` | `abd0811` | ported | `Events/DeauthorizeConnectionOnANameNeverCreatedIsRejected.cs` |
| `events.deauthorize-connection-state-transition` | `4df2823` | ported | `Events/DeauthorizeConnectionStateTransition.cs` |
| `events.default-bus-takes-put-events-by-omitted-name-by-name-and-by-arn` | `8105249` | ported | `Events/DefaultBusTakesPutEventsByOmittedNameByNameAndByArn.cs` |
| `events.default-event-bus-listed` | `4df2823` | ported | `Events/DefaultEventBusListed.cs` |
| `events.delete-archive-not-blocked-by-in-flight-replay-and-start-replay-on-it-refused` | `4df2823` | ported | `Events/DeleteArchiveNotBlockedByInFlightReplayAndStartReplayOnItRefused.cs` |
| `events.delete-archive-removes-it` | `4df2823` | ported | `Events/DeleteArchiveRemovesIt.cs` |
| `events.delete-connection-eventually-not-found` | `4df2823` | ported | `Events/DeleteConnectionEventuallyNotFound.cs` |
| `events.delete-connection-in-use-by-api-destination-allowed` | `4df2823` | ported | `Events/DeleteConnectionInUseByApiDestinationAllowed.cs` |
| `events.delete-connection-on-a-name-never-created-is-rejected` | `abd0811` | ported | `Events/DeleteConnectionOnANameNeverCreatedIsRejected.cs` |
| `events.delete-default-event-bus-protected` | `4df2823` | ported | `Events/DeleteDefaultEventBusProtected.cs` |
| `events.delete-endpoint-nonexistent-not-found` | `4df2823` | ported | `Events/DeleteEndpointNonexistentNotFound.cs` |
| `events.delete-event-bus-blocked-while-a-rule-remains-and-succeeds-once-removed` | `4df2823` | ported | `Events/DeleteEventBusBlockedWhileARuleRemainsAndSucceedsOnceRemoved.cs` |
| `events.delete-event-bus-blocked-while-an-archive-targets-it` | `4df2823` | ported | `Events/DeleteEventBusBlockedWhileAnArchiveTargetsIt.cs` |
| `events.delete-event-bus-empty-name-rejected` | `5861b92` | ported | `Events/DeleteEventBusEmptyNameRejected.cs` |
| `events.delete-event-bus-removes-resource` | `4df2823` | ported | `Events/DeleteEventBusRemovesResource.cs` |
| `events.delete-nonexistent-rule-is-idempotent` | `4df2823` | ported | `Events/DeleteNonexistentRuleIsIdempotent.cs` |
| `events.delete-partner-event-source-disabled-operation-blocked` | `4df2823` | ported | `Events/DeletePartnerEventSourceDisabledOperationBlocked.cs` |
| `events.delete-rule-event-bus-name-outside-pattern-rejected` | `5861b92` | ported | `Events/DeleteRuleEventBusNameOutsidePatternRejected.cs` |
| `events.delete-rule-event-bus-name-over-1600-characters-rejected` | `5861b92` | ported | `Events/DeleteRuleEventBusNameOver1600CharactersRejected.cs` |
| `events.delete-rule-name-outside-pattern-rejected` | `5861b92` | ported | `Events/DeleteRuleNameOutsidePatternRejected.cs` |
| `events.delete-rule-name-over-64-chars-rejected` | `5861b92` | ported | `Events/DeleteRuleNameOver64CharsRejected.cs` |
| `events.delete-rule-removes-it` | `4df2823` | ported | `Events/DeleteRuleRemovesIt.cs` |
| `events.delete-rule-with-targets-requires-force` | `4df2823` | ported | `Events/DeleteRuleWithTargetsRequiresForce.cs` |
| `events.delete-rule-without-event-bus-name-leaves-custom-bus-rule-in-place` | `4df2823` | ported | `Events/DeleteRuleWithoutEventBusNameLeavesCustomBusRuleInPlace.cs` |
| `events.deploy-cfn-bus-target-with-a-stack-created-execution-role-forwards-events-to-the-destination-bus` | `4df2823` | not ported | CloudFormation stacks |
| `events.deploy-cfn-event-bus-policy-admits-the-named-role-and-a-stack-update-removing-it-denies-again` | `4df2823` | not ported | CloudFormation stacks |
| `events.deploy-cfn-schedule-rule-fires-into-its-target-and-a-stack-update-disabling-it-stops-firing` | `4df2823` | not ported | CloudFormation stacks |
| `events.deploy-cfn-target-dead-letter-config-captures-undeliverable-events-until-a-stack-update-adds-the-queue-policy` | `4df2823` | not ported | CloudFormation stacks |
| `events.deploy-eventbus-rule-target-cfn-then-put-events-delivers` | `4df2823` | not ported | CloudFormation stacks |
| `events.describe-connection-redacts-secret-auth-material` | `4df2823` | ported | `Events/DescribeConnectionRedactsSecretAuthMaterial.cs` |
| `events.describe-endpoint-nonexistent-not-found` | `4df2823` | ported | `Events/DescribeEndpointNonexistentNotFound.cs` |
| `events.describe-event-bus-name-or-arn-outside-pattern-rejected` | `5861b92` | ported | `Events/DescribeEventBusNameOrArnOutsidePatternRejected.cs` |
| `events.describe-event-bus-name-over-1600-characters-rejected` | `5861b92` | ported | `Events/DescribeEventBusNameOver1600CharactersRejected.cs` |
| `events.describe-event-source-nonexistent-not-found` | `4df2823` | ported | `Events/DescribeEventSourceNonexistentNotFound.cs` |
| `events.describe-nonexistent-event-bus-fails` | `4df2823` | ported | `Events/DescribeNonexistentEventBusFails.cs` |
| `events.describe-nonexistent-rule-fails` | `4df2823` | ported | `Events/DescribeNonexistentRuleFails.cs` |
| `events.describe-partner-event-source-nonexistent-not-found` | `4df2823` | ported | `Events/DescribePartnerEventSourceNonexistentNotFound.cs` |
| `events.describe-replay-nonexistent-not-found` | `4df2823` | ported | `Events/DescribeReplayNonexistentNotFound.cs` |
| `events.disabled-bus-key-stops-delivery-dead-letters-encrypted-events-until-reenabled` | `abd0811` | not ported | KMS keys |
| `events.disabled-rule-keeps-its-ecs-target-and-delete-is-still-rejected-until-removed` | `5861b92` | ported | `Events/DisabledRuleKeepsItsEcsTargetAndDeleteIsStillRejectedUntilRemoved.cs` |
| `events.disabled-rule-with-a-dead-letter-configured-target-drops-the-event-instead-of-dead-lettering-it` | `4df2823` | known gap: EventBridgeUngrantedTargets | `Events/DisabledRuleWithADeadLetterConfiguredTargetDropsTheEventInsteadOfDeadLetteringIt.cs` |
| `events.e2e-bus-rule-archive-replay-redelivers-event` | `4df2823` | ported | `Events/E2eBusRuleArchiveReplayRedeliversEvent.cs` |
| `events.e2e-partner-event-source-activation-to-ingestion-flow` | `4df2823` | ported | `Events/E2EPartnerEventSourceActivationToIngestionFlow.cs` |
| `events.empty-string-pattern-delivers-only-empty-strings-and-arrays-holding-one` | `f50b34c` | ported | `Events/EmptyStringPatternDeliversOnlyEmptyStringsAndArraysHoldingOne.cs` |
| `events.empty-string-rule-delivers-only-events-whose-value-or-an-element-is-the-empty-string` | `f50b34c` | ported | `Events/EmptyStringRuleDeliversOnlyEventsWhoseValueOrAnElementIsTheEmptyString.cs` |
| `events.empty-string-rule-withholds-blank-null-zero-false-empty-array-object-and-absent-values` | `f50b34c` | ported | `Events/EmptyStringRuleWithholdsBlankNullZeroFalseEmptyArrayObjectAndAbsentValues.cs` |
| `events.enable-disable-rule-roundtrip` | `4df2823` | ported | `Events/EnableDisableRuleRoundtrip.cs` |
| `events.enable-nonexistent-rule-fails` | `4df2823` | ported | `Events/EnableNonexistentRuleFails.cs` |
| `events.endpoint-failover-routing-config-managed` | `4df2823` | ported | `Events/EndpointFailoverRoutingConfigManaged.cs` |
| `events.endpoint-lifecycle-create-active-delete-404` | `4df2823` | ported | `Events/EndpointLifecycleCreateActiveDelete404.cs` |
| `events.endpoint-routing-config-round-trip` | `4df2823` | ported | `Events/EndpointRoutingConfigRoundTrip.cs` |
| `events.equals-ignore-case-operand-that-is-not-a-string-rejected-and-no-rule-created` | `f50b34c` | ported | `Events/EqualsIgnoreCaseOperandThatIsNotAStringRejectedAndNoRuleCreated.cs` |
| `events.equals-ignore-case-rule-folds-case-of-strings-and-array-elements-but-not-numbers-or-null` | `5861b92` | ported | `Events/EqualsIgnoreCaseRuleFoldsCaseOfStringsAndArrayElementsButNotNumbersOrNull.cs` |
| `events.event-bus-dead-letter-config-rejects-non-sqs-arns-and-keeps-prior-config` | `4df2823` | ported | `Events/EventBusDeadLetterConfigRejectsNonSqsArnsAndKeepsPriorConfig.cs` |
| `events.event-bus-prefix-listing-and-describe-track-create-and-delete-while-default-survives` | `abd0811` | ported | `Events/EventBusPrefixListingAndDescribeTrackCreateAndDeleteWhileDefaultSurvives.cs` |
| `events.event-bus-tag-limit-counts-tags-already-on-the-bus-and-overwrites-do-not-count` | `4df2823` | ported | `Events/EventBusTagLimitCountsTagsAlreadyOnTheBusAndOverwritesDoNotCount.cs` |
| `events.event-pattern-over-2048-characters-rejected-counting-whitespace-and-the-rule-keeps-its-pattern` | `4df2823` | ported | `Events/EventPatternOver2048CharactersRejectedCountingWhitespaceAndTheRuleKeepsItsPattern.cs` |
| `events.events-archive-replay-filter-arn-naming-a-rule-on-another-bus-rejected` | `4df2823` | ported | `Events/EventsArchiveReplayFilterArnNamingARuleOnAnotherBusRejected.cs` |
| `events.events-archive-replay-to-a-bus-other-than-the-archive-source-rejected` | `4df2823` | ported | `Events/EventsArchiveReplayToABusOtherThanTheArchiveSourceRejected.cs` |
| `events.events-archive-stores-only-the-events-matching-its-event-pattern` | `4df2823` | ported | `Events/EventsArchiveStoresOnlyTheEventsMatchingItsEventPattern.cs` |
| `events.events-create-archive-with-an-invalid-event-pattern-rejected` | `4df2823` | ported | `Events/EventsCreateArchiveWithAnInvalidEventPatternRejected.cs` |
| `events.exists-matches-on-the-resources-field-inside-or-and-beside-a-value-alternative` | `5861b92` | known gap: EmulatorBudget | `Events/ExistsMatchesOnTheResourcesFieldInsideOrAndBesideAValueAlternative.cs` |
| `events.exists-operand-that-is-not-a-boolean-rejected-and-no-rule-created` | `f50b34c` | ported | `Events/ExistsOperandThatIsNotABooleanRejectedAndNoRuleCreated.cs` |
| `events.exists-reads-a-dotted-key-as-a-path-and-withholds-case-variant-keys` | `8105249` | ported | `Events/ExistsReadsADottedKeyAsAPathAndWithholdsCaseVariantKeys.cs` |
| `events.exists-true-rule-withholds-events-whose-leaf-sits-under-a-scalar-or-keyless-parent` | `5861b92` | ported | `Events/ExistsTrueRuleWithholdsEventsWhoseLeafSitsUnderAScalarOrKeylessParent.cs` |
| `events.exists-verdicts-are-complementary-across-scalar-and-array-element-types` | `5861b92` | known gap: EmulatorBudget | `Events/ExistsVerdictsAreComplementaryAcrossScalarAndArrayElementTypes.cs` |
| `events.express-and-standard-state-machine-targets-start-with-the-envelope-as-input-named-after-the-event-id` | `4df2823` | not ported | Step Functions targets |
| `events.identity-explicit-deny-overrides-a-bus-policy-allow-naming-the-same-role` | `4df2823` | ported | `Events/IdentityExplicitDenyOverridesABusPolicyAllowNamingTheSameRole.cs` |
| `events.identity-policy-events-source-condition-denies-put-events-for-any-other-source` | `4df2823` | ported | `Events/IdentityPolicyEventsSourceConditionDeniesPutEventsForAnyOtherSource.cs` |
| `events.input-transformer-array-paths-render-elements-slices-and-null-exactly` | `4df2823` | ported | `Events/InputTransformerArrayPathsRenderElementsSlicesAndNullExactly.cs` |
| `events.input-transformer-plain-text-template-does-not-escape-strings-and-dead-letters-invalid-json` | `4df2823` | ported | `Events/InputTransformerPlainTextTemplateDoesNotEscapeStringsAndDeadLettersInvalidJson.cs` |
| `events.input-transformer-unsupported-input-path-forms-rejected-and-targets-unchanged` | `4df2823` | ported | `Events/InputTransformerUnsupportedInputPathFormsRejectedAndTargetsUnchanged.cs` |
| `events.kinesis-partition-key-path-renders-numbers-and-objects-as-json-and-an-absent-field-as-empty-object` | `4df2823` | not ported | Kinesis targets |
| `events.lambda-target-function-error-is-retried-by-lambda-and-never-dead-lettered-by-the-rule` | `4df2823` | not ported | Lambda targets |
| `events.lambda-target-is-invoked-asynchronously-and-its-on-success-destination-records-the-envelope` | `4df2823` | not ported | Lambda targets |
| `events.list-archives-filters-by-prefix-and-source` | `4df2823` | ported | `Events/ListArchivesFiltersByPrefixAndSource.cs` |
| `events.list-connections-filters-are-mutually-exclusive` | `4df2823` | ported | `Events/ListConnectionsFiltersAreMutuallyExclusive.cs` |
| `events.list-connections-paginates-with-limit-and-next-token` | `abd0811` | ported | `Events/ListConnectionsPaginatesWithLimitAndNextToken.cs` |
| `events.list-event-buses-includes-default-and-custom` | `4df2823` | ported | `Events/ListEventBusesIncludesDefaultAndCustom.cs` |
| `events.list-event-buses-limit-above-the-documented-maximum-rejected` | `abd0811` | ported | `Events/ListEventBusesLimitAboveTheDocumentedMaximumRejected.cs` |
| `events.list-event-buses-name-prefix-over-256-rejected` | `5861b92` | ported | `Events/ListEventBusesNamePrefixOver256Rejected.cs` |
| `events.list-event-buses-next-token-of-2049-characters-rejected` | `5861b92` | ported | `Events/ListEventBusesNextTokenOf2049CharactersRejected.cs` |
| `events.list-event-buses-paginates-with-limit-and-next-token` | `4df2823` | ported | `Events/ListEventBusesPaginatesWithLimitAndNextToken.cs` |
| `events.list-partner-event-source-accounts-unknown-source-not-found` | `4df2823` | ported | `Events/ListPartnerEventSourceAccountsUnknownSourceNotFound.cs` |
| `events.list-partner-event-sources-disabled-account-denied` | `4df2823` | ported | `Events/ListPartnerEventSourcesDisabledAccountDenied.cs` |
| `events.list-replays-combined-filters-rejected` | `4df2823` | ported | `Events/ListReplaysCombinedFiltersRejected.cs` |
| `events.list-replays-source-filter-naming-an-event-bus-rejected` | `8105249` | ported | `Events/ListReplaysSourceFilterNamingAnEventBusRejected.cs` |
| `events.list-replays-source-filter-partitions-by-archive-and-outlives-archive-deletion` | `8105249` | ported | `Events/ListReplaysSourceFilterPartitionsByArchiveAndOutlivesArchiveDeletion.cs` |
| `events.list-rule-names-by-target` | `4df2823` | ported | `Events/ListRuleNamesByTarget.cs` |
| `events.list-rule-names-by-target-limit-above-one-hundred-rejected` | `5861b92` | ported | `Events/ListRuleNamesByTargetLimitAboveOneHundredRejected.cs` |
| `events.list-rule-names-by-target-paginates-with-limit-and-next-token` | `4df2823` | ported | `Events/ListRuleNamesByTargetPaginatesWithLimitAndNextToken.cs` |
| `events.list-rules-empty-name-prefix-rejected` | `5861b92` | ported | `Events/ListRulesEmptyNamePrefixRejected.cs` |
| `events.list-rules-pagination-and-name-prefix-exactness` | `4df2823` | ported | `Events/ListRulesPaginationAndNamePrefixExactness.cs` |
| `events.list-targets-by-rule-limit-above-one-hundred-rejected` | `5861b92` | ported | `Events/ListTargetsByRuleLimitAboveOneHundredRejected.cs` |
| `events.list-targets-by-rule-paginates-with-limit-and-next-token` | `4df2823` | ported | `Events/ListTargetsByRulePaginatesWithLimitAndNextToken.cs` |
| `events.log-group-target-dead-letters-events-timed-too-old-or-too-far-ahead-while-a-current-event-is-written` | `4df2823` | not ported | CloudWatch Logs targets |
| `events.monthly-cron-rule-round-trips-and-omits-event-pattern` | `5861b92` | ported | `Events/MonthlyCronRuleRoundTripsAndOmitsEventPattern.cs` |
| `events.nested-null-leaf-rule-delivers-events-whose-leaf-is-null-and-whose-sibling-key-matches` | `f50b34c` | ported | `Events/NestedNullLeafRuleDeliversEventsWhoseLeafIsNullAndWhoseSiblingKeyMatches.cs` |
| `events.nested-or-inside-detail-agrees-between-test-event-pattern-and-real-delivery` | `4df2823` | ported | `Events/NestedOrInsideDetailAgreesBetweenTestEventPatternAndRealDelivery.cs` |
| `events.null-pattern-withholds-empty-string-null-text-and-arrays-without-null` | `f50b34c` | ported | `Events/NullPatternWithholdsEmptyStringNullTextAndArraysWithoutNull.cs` |
| `events.null-rule-withholds-string-number-boolean-and-empty-forms-and-delivers-null-and-arrays-holding-it` | `f50b34c` | ported | `Events/NullRuleWithholdsStringNumberBooleanAndEmptyFormsAndDeliversNullAndArraysHoldingIt.cs` |
| `events.numeric-band-rule-delivers-every-in-band-number-form-and-array-with-an-in-band-element` | `5861b92` | ported | `Events/NumericBandRuleDeliversEveryInBandNumberFormAndArrayWithAnInBandElement.cs` |
| `events.numeric-equality-folds-negative-zero-and-separates-doubles-past-the-sixth-decimal` | `8105249` | ported | `Events/NumericEqualityFoldsNegativeZeroAndSeparatesDoublesPastTheSixthDecimal.cs` |
| `events.numeric-equals-never-delivers-a-string-null-or-boolean-and-spans-every-number-spelling` | `5861b92` | ported | `Events/NumericEqualsNeverDeliversAStringNullOrBooleanAndSpansEveryNumberSpelling.cs` |
| `events.numeric-range-rule-delivers-events-with-an-in-band-element-of-an-object-array` | `f50b34c` | ported | `Events/NumericRangeRuleDeliversEventsWithAnInBandElementOfAnObjectArray.cs` |
| `events.oauth-connection-non-https-authorization-endpoint-rejected` | `4df2823` | ported | `Events/OauthConnectionNonHttpsAuthorizationEndpointRejected.cs` |
| `events.oauth-connection-with-unreachable-endpoint-deauthorizes-and-its-destination-is-inactive` | `4df2823` | ported | `Events/OauthConnectionWithUnreachableEndpointDeauthorizesAndItsDestinationIsInactive.cs` |
| `events.or-arrays-at-two-depths-and-together-and-deliver-only-events-satisfying-both` | `5861b92` | ported | `Events/OrArraysAtTwoDepthsAndTogetherAndDeliverOnlyEventsSatisfyingBoth.cs` |
| `events.or-branches-match-strings-numbers-null-and-arrays-each-by-its-own-type` | `f50b34c` | ported | `Events/OrBranchesMatchStringsNumbersNullAndArraysEachByItsOwnType.cs` |
| `events.or-rule-withholds-events-that-satisfy-no-branch-or-fail-the-key-beside-it` | `f50b34c` | ported | `Events/OrRuleWithholdsEventsThatSatisfyNoBranchOrFailTheKeyBesideIt.cs` |
| `events.overlapping-put-rule-writers-refused-with-concurrent-modification` | `763441b` | ported | `Events/OverlappingPutRuleWritersRefusedWithConcurrentModification.cs` |
| `events.partner-event-source-lifecycle-create-rejected-non-partner` | `4df2823` | ported | `Events/PartnerEventSourceLifecycleCreateRejectedNonPartner.cs` |
| `events.policy-scoped-to-one-bus-rules-denies-put-targets-on-the-same-rule-name-on-another-bus` | `4df2823` | ported | `Events/PolicyScopedToOneBusRulesDeniesPutTargetsOnTheSameRuleNameOnAnotherBus.cs` |
| `events.prefix-ignore-case-archive-withholds-values-that-only-resemble-the-operand` | `f50b34c` | ported | `Events/PrefixIgnoreCaseArchiveWithholdsValuesThatOnlyResembleTheOperand.cs` |
| `events.prefix-on-the-envelope-time-withholds-events-stamped-outside-the-named-hours` | `8105249` | ported | `Events/PrefixOnTheEnvelopeTimeWithholdsEventsStampedOutsideTheNamedHours.cs` |
| `events.prefix-operand-that-is-not-a-string-rejected-and-no-rule-created` | `f50b34c` | ported | `Events/PrefixOperandThatIsNotAStringRejectedAndNoRuleCreated.cs` |
| `events.put-and-remove-permission-conflicting-parameters-rejected` | `4df2823` | ported | `Events/PutAndRemovePermissionConflictingParametersRejected.cs` |
| `events.put-events-blank-source-and-detail-type-route-verbatim-and-a-padded-detail-arrives-parsed` | `8105249` | ported | `Events/PutEventsBlankSourceAndDetailTypeRouteVerbatimAndAPaddedDetailArrivesParsed.cs` |
| `events.put-events-detail-integer-one-past-int64-range-rejected` | `8105249` | ported | `Events/PutEventsDetailIntegerOnePastInt64RangeRejected.cs` |
| `events.put-events-detail-json-nesting-depth-limit` | `4df2823` | ported | `Events/PutEventsDetailJsonNestingDepthLimit.cs` |
| `events.put-events-detail-nested-one-thousand-levels-fails-only-that-entry-rejected` | `5861b92` | ported | `Events/PutEventsDetailNestedOneThousandLevelsFailsOnlyThatEntryRejected.cs` |
| `events.put-events-detail-that-is-json-but-not-an-object-rejected` | `4df2823` | ported | `Events/PutEventsDetailThatIsJsonButNotAnObjectRejected.cs` |
| `events.put-events-empty-and-hundred-entry-requests-rejected-whole-while-one-entry-delivers` | `8105249` | ported | `Events/PutEventsEmptyAndHundredEntryRequestsRejectedWholeWhileOneEntryDelivers.cs` |
| `events.put-events-empty-string-members-fail-as-missing-and-a-blank-detail-as-malformed-rejected` | `8105249` | ported | `Events/PutEventsEmptyStringMembersFailAsMissingAndABlankDetailAsMalformedRejected.cs` |
| `events.put-events-endpoint-id-delivers-to-primary-and-replicates-to-secondary` | `4df2823` | ported | `Events/PutEventsEndpointIdDeliversToPrimaryAndReplicatesToSecondary.cs` |
| `events.put-events-endpoint-id-with-unrelated-event-bus-name-rejected` | `4df2823` | ported | `Events/PutEventsEndpointIdWithUnrelatedEventBusNameRejected.cs` |
| `events.put-events-entries-over-ten-rejected-whole-and-exactly-ten-delivers` | `abd0811` | ported | `Events/PutEventsEntriesOverTenRejectedWholeAndExactlyTenDelivers.cs` |
| `events.put-events-entries-without-source-detail-type-or-detail-fail-each-entry-not-the-request-rejected` | `8105249` | ported | `Events/PutEventsEntriesWithoutSourceDetailTypeOrDetailFailEachEntryNotTheRequestRejected.cs` |
| `events.put-events-failed-entries-resubmitted-unchanged-rejected-again-until-corrected` | `8105249` | ported | `Events/PutEventsFailedEntriesResubmittedUnchangedRejectedAgainUntilCorrected.cs` |
| `events.put-events-identical-entries-each-get-their-own-event-id-and-each-is-delivered` | `8105249` | ported | `Events/PutEventsIdenticalEntriesEachGetTheirOwnEventIdAndEachIsDelivered.cs` |
| `events.put-events-malformed-detail-entry-fails` | `4df2823` | ported | `Events/PutEventsMalformedDetailEntryFails.cs` |
| `events.put-events-missing-members-report-source-then-detail-type-then-detail-ahead-of-malformed-detail-rejected` | `8105249` | ported | `Events/PutEventsMissingMembersReportSourceThenDetailTypeThenDetailAheadOfMalformedDetailRejected.cs` |
| `events.put-events-missing-source-entry-fails` | `4df2823` | ported | `Events/PutEventsMissingSourceEntryFails.cs` |
| `events.put-events-nonexistent-bus-silently-dropped` | `4df2823` | ported | `Events/PutEventsNonexistentBusSilentlyDropped.cs` |
| `events.put-events-numeric-precision-preserved` | `4df2823` | ported | `Events/PutEventsNumericPrecisionPreserved.cs` |
| `events.put-events-one-mebibyte-request-limit-refused-whole-and-large-event-delivers-intact` | `4df2823` | ported | `Events/PutEventsOneMebibyteRequestLimitRefusedWholeAndLargeEventDeliversIntact.cs` |
| `events.put-events-partial-failure-invalid-entry` | `4df2823` | ported | `Events/PutEventsPartialFailureInvalidEntry.cs` |
| `events.put-events-partial-failure-positional-alignment` | `4df2823` | ported | `Events/PutEventsPartialFailurePositionalAlignment.cs` |
| `events.put-events-request-one-byte-over-one-mib-rejected-and-at-one-mib-accepted` | `5861b92` | ported | `Events/PutEventsRequestOneByteOverOneMibRejectedAndAtOneMibAccepted.cs` |
| `events.put-events-resources-are-delivered-verbatim-and-an-empty-string-resource-routes-its-own-rule` | `8105249` | ported | `Events/PutEventsResourcesAreDeliveredVerbatimAndAnEmptyStringResourceRoutesItsOwnRule.cs` |
| `events.put-events-size-limit-counts-utf8-bytes-not-characters-rejected` | `5861b92` | ported | `Events/PutEventsSizeLimitCountsUtf8BytesNotCharactersRejected.cs` |
| `events.put-events-target-without-resource-policy-blocks-delivery` | `4df2823` | known gap: EventBridgeUngrantedTargets | `Events/PutEventsTargetWithoutResourcePolicyBlocksDelivery.cs` |
| `events.put-events-time-member-counts-fourteen-bytes-toward-the-size-limit-rejected` | `5861b92` | ported | `Events/PutEventsTimeMemberCountsFourteenBytesTowardTheSizeLimitRejected.cs` |
| `events.put-events-time-member-truncates-to-the-second-and-routes-a-time-prefix-rule` | `8105249` | ported | `Events/PutEventsTimeMemberTruncatesToTheSecondAndRoutesATimePrefixRule.cs` |
| `events.put-events-trace-header-reaches-sqs-targets-as-aws-trace-header` | `4df2823` | ported | `Events/PutEventsTraceHeaderReachesSqsTargetsAsAwsTraceHeader.cs` |
| `events.put-events-triggers-matched-target-delivery` | `4df2823` | ported | `Events/PutEventsTriggersMatchedTargetDelivery.cs` |
| `events.put-events-unicode-detail-round-trip` | `4df2823` | ported | `Events/PutEventsUnicodeDetailRoundTrip.cs` |
| `events.put-events-unmatched-entry-not-delivered` | `4df2823` | ported | `Events/PutEventsUnmatchedEntryNotDelivered.cs` |
| `events.put-events-valid-returns-event-id` | `4df2823` | ported | `Events/PutEventsValidReturnsEventId.cs` |
| `events.put-partner-events-non-partner-account-denied` | `4df2823` | ported | `Events/PutPartnerEventsNonPartnerAccountDenied.cs` |
| `events.put-permission-malformed-principal-action-and-statement-id-rejected` | `abd0811` | ported | `Events/PutPermissionMalformedPrincipalActionAndStatementIdRejected.cs` |
| `events.put-permission-same-statement-id-replaces-and-remove-all-clears-policy` | `4df2823` | ported | `Events/PutPermissionSameStatementIdReplacesAndRemoveAllClearsPolicy.cs` |
| `events.put-remove-permission-roundtrip` | `4df2823` | ported | `Events/PutRemovePermissionRoundtrip.cs` |
| `events.put-rule-and-create-archive-or-patterns-over-one-thousand-combinations-rejected` | `8105249` | ported | `Events/PutRuleAndCreateArchiveOrPatternsOverOneThousandCombinationsRejected.cs` |
| `events.put-rule-anything-but-ignore-case-list-with-a-number-rejected-and-no-rule-created` | `abd0811` | ported | `Events/PutRuleAnythingButIgnoreCaseListWithANumberRejectedAndNoRuleCreated.cs` |
| `events.put-rule-anything-but-suffix-or-wildcard-number-operand-rejected-and-no-rule-stored` | `f50b34c` | ported | `Events/PutRuleAnythingButSuffixOrWildcardNumberOperandRejectedAndNoRuleStored.cs` |
| `events.put-rule-anything-but-wildcard-list-holding-a-number-rejected-while-an-all-string-list-is-stored` | `8105249` | ported | `Events/PutRuleAnythingButWildcardListHoldingANumberRejectedWhileAnAllStringListIsStored.cs` |
| `events.put-rule-default-state-enabled` | `4df2823` | ported | `Events/PutRuleDefaultStateEnabled.cs` |
| `events.put-rule-invalid-pattern-fails` | `4df2823` | ported | `Events/PutRuleInvalidPatternFails.cs` |
| `events.put-rule-invalid-schedule-expression-rejected` | `4df2823` | ported | `Events/PutRuleInvalidScheduleExpressionRejected.cs` |
| `events.put-rule-new-pattern-stops-old-matches-and-keeps-targets` | `4df2823` | ported | `Events/PutRuleNewPatternStopsOldMatchesAndKeepsTargets.cs` |
| `events.put-rule-nonexistent-bus-fails` | `4df2823` | ported | `Events/PutRuleNonexistentBusFails.cs` |
| `events.put-rule-refuses-a-numeric-operand-no-double-represents-and-keeps-the-stored-pattern` | `abd0811` | ported | `Events/PutRuleRefusesANumericOperandNoDoubleRepresentsAndKeepsTheStoredPattern.cs` |
| `events.put-rule-role-arn-of-1601-characters-rejected-and-an-unassumable-role-refused` | `5861b92` | ported | `Events/PutRuleRoleArnOf1601CharactersRejectedAndAnUnassumableRoleRefused.cs` |
| `events.put-rule-schedule-expression-grammar-rejection` | `4df2823` | ported | `Events/PutRuleScheduleExpressionGrammarRejection.cs` |
| `events.put-rule-schedule-expression-over-256-characters-rejected` | `5861b92` | ported | `Events/PutRuleScheduleExpressionOver256CharactersRejected.cs` |
| `events.put-rule-update-replaces-omitted-fields-and-ignores-tags` | `4df2823` | ported | `Events/PutRuleUpdateReplacesOmittedFieldsAndIgnoresTags.cs` |
| `events.put-rule-update-to-a-cron-with-both-day-fields-rejected-keeping-the-old-schedule` | `5861b92` | ported | `Events/PutRuleUpdateToACronWithBothDayFieldsRejectedKeepingTheOldSchedule.cs` |
| `events.put-rule-update-without-pattern-or-schedule-rejected-keeping-the-existing-trigger` | `5861b92` | ported | `Events/PutRuleUpdateWithoutPatternOrScheduleRejectedKeepingTheExistingTrigger.cs` |
| `events.put-rule-without-pattern-or-schedule-rejected` | `4df2823` | ported | `Events/PutRuleWithoutPatternOrScheduleRejected.cs` |
| `events.put-target-role-retry-policy-and-dead-letter-config-roundtrip-then-role-replaced` | `4df2823` | ported | `Events/PutTargetRoleRetryPolicyAndDeadLetterConfigRoundtripThenRoleReplaced.cs` |
| `events.put-targets-and-list` | `4df2823` | ported | `Events/PutTargetsAndList.cs` |
| `events.put-targets-duplicate-id-in-one-request-rejected` | `4df2823` | ported | `Events/PutTargetsDuplicateIdInOneRequestRejected.cs` |
| `events.put-targets-empty-and-over-100-entry-lists-rejected` | `5861b92` | ported | `Events/PutTargetsEmptyAndOver100EntryListsRejected.cs` |
| `events.put-targets-exceeds-max-limit` | `4df2823` | ported | `Events/PutTargetsExceedsMaxLimit.cs` |
| `events.put-targets-fifo-sqs-dead-letter-config-rejected` | `4df2823` | ported | `Events/PutTargetsFifoSqsDeadLetterConfigRejected.cs` |
| `events.put-targets-malformed-arn-rejected-atomically` | `4df2823` | ported | `Events/PutTargetsMalformedArnRejectedAtomically.cs` |
| `events.put-targets-new-id-on-full-rule-rejected-while-same-id-upsert-accepted` | `4df2823` | ported | `Events/PutTargetsNewIdOnFullRuleRejectedWhileSameIdUpsertAccepted.cs` |
| `events.put-targets-non-ascii-header-value-on-queue-target-rejected-as-unsupported-parameter` | `5861b92` | ported | `Events/PutTargetsNonAsciiHeaderValueOnQueueTargetRejectedAsUnsupportedParameter.cs` |
| `events.put-targets-nonexistent-rule-fails` | `4df2823` | ported | `Events/PutTargetsNonexistentRuleFails.cs` |
| `events.put-targets-omitted-role-arn-rejected-leaves-prior-target-unchanged` | `4df2823` | ported | `Events/PutTargetsOmittedRoleArnRejectedLeavesPriorTargetUnchanged.cs` |
| `events.put-targets-propagate-tags-outside-enum-rejected` | `5861b92` | ported | `Events/PutTargetsPropagateTagsOutsideEnumRejected.cs` |
| `events.put-targets-query-string-value-with-a-control-character-rejected` | `5861b92` | ported | `Events/PutTargetsQueryStringValueWithAControlCharacterRejected.cs` |
| `events.put-targets-retry-policy-above-documented-maxima-rejected` | `4df2823` | ported | `Events/PutTargetsRetryPolicyAboveDocumentedMaximaRejected.cs` |
| `events.put-targets-role-arn-over-1600-characters-rejected` | `5861b92` | ported | `Events/PutTargetsRoleArnOver1600CharactersRejected.cs` |
| `events.put-targets-same-id-new-arn-moves-delivery-to-the-new-queue` | `4df2823` | ported | `Events/PutTargetsSameIdNewArnMovesDeliveryToTheNewQueue.cs` |
| `events.put-targets-sns-fifo-topic-target-rejected` | `4df2823` | ported | `Events/PutTargetsSnsFifoTopicTargetRejected.cs` |
| `events.put-targets-target-arn-over-1600-characters-rejected` | `5861b92` | ported | `Events/PutTargetsTargetArnOver1600CharactersRejected.cs` |
| `events.put-targets-with-role-arn-denied-without-iam-pass-role-until-granted` | `4df2823` | ported | `Events/PutTargetsWithRoleArnDeniedWithoutIamPassRoleUntilGranted.cs` |
| `events.queue-policy-deny-and-missing-allow-both-dead-letter-as-no-resource-without-retries` | `4df2823` | known gap: EventBridgeUngrantedTargets | `Events/QueuePolicyDenyAndMissingAllowBothDeadLetterAsNoResourceWithoutRetries.cs` |
| `events.recreated-event-bus-inherits-no-tags-policy-or-description` | `4df2823` | ported | `Events/RecreatedEventBusInheritsNoTagsPolicyOrDescription.cs` |
| `events.remove-permission-nonexistent-fails` | `4df2823` | ported | `Events/RemovePermissionNonexistentFails.cs` |
| `events.remove-targets-leaves-exactly-the-untouched-target-before-emptying-and-deleting-rule` | `abd0811` | ported | `Events/RemoveTargetsLeavesExactlyTheUntouchedTargetBeforeEmptyingAndDeletingRule.cs` |
| `events.remove-targets-removes-them` | `4df2823` | ported | `Events/RemoveTargetsRemovesThem.cs` |
| `events.remove-targets-unknown-id-is-lenient` | `4df2823` | ported | `Events/RemoveTargetsUnknownIdIsLenient.cs` |
| `events.repeated-pattern-key-is-judged-by-its-last-occurrence-on-test-and-live-rules` | `8105249` | ported | `Events/RepeatedPatternKeyIsJudgedByItsLastOccurrenceOnTestAndLiveRules.cs` |
| `events.replay-completion-populates-timestamps-and-list-state-filter-discriminates` | `4df2823` | ported | `Events/ReplayCompletionPopulatesTimestampsAndListStateFilterDiscriminates.cs` |
| `events.replay-reaches-completed` | `4df2823` | ported | `Events/ReplayReachesCompleted.cs` |
| `events.resource-tag-condition-scopes-disable-rule-to-rules-carrying-the-tag` | `4df2823` | ported | `Events/ResourceTagConditionScopesDisableRuleToRulesCarryingTheTag.cs` |
| `events.role-backed-targets-without-role-arn-rejected-and-rule-keeps-no-target` | `f50b34c` | ported | `Events/RoleBackedTargetsWithoutRoleArnRejectedAndRuleKeepsNoTarget.cs` |
| `events.rule-on-the-envelope-account-and-region-routes-only-this-accounts-events-here` | `4df2823` | ported | `Events/RuleOnTheEnvelopeAccountAndRegionRoutesOnlyThisAccountsEventsHere.cs` |
| `events.rule-scoped-to-event-bus-isolation` | `4df2823` | ported | `Events/RuleScopedToEventBusIsolation.cs` |
| `events.schedule-rule-on-custom-bus-rejected` | `4df2823` | ported | `Events/ScheduleRuleOnCustomBusRejected.cs` |
| `events.schedule-rule-on-default-bus-accepted` | `4df2823` | ported | `Events/ScheduleRuleOnDefaultBusAccepted.cs` |
| `events.sns-target-on-a-kms-encrypted-topic-dead-letters-as-no-permissions-until-the-key-policy-grants-events` | `abd0811` | not ported | KMS keys |
| `events.sns-target-publishes-the-compact-envelope-and-a-plain-text-template-keeps-its-quotes` | `4df2823` | ported | `Events/SnsTargetPublishesTheCompactEnvelopeAndAPlainTextTemplateKeepsItsQuotes.cs` |
| `events.sns-target-without-topic-policy-dead-letters-as-access-denied-until-the-policy-grants-publish` | `4df2823` | known gap: EventBridgeUngrantedTargets | `Events/SnsTargetWithoutTopicPolicyDeadLettersAsAccessDeniedUntilThePolicyGrantsPublish.cs` |
| `events.sqs-target-encrypted-with-a-key-events-cannot-use-dead-letters-until-the-key-policy-grants-it` | `4df2823` | not ported | KMS keys |
| `events.sqs-target-message-group-id-json-path-resolves-per-event` | `4df2823` | ported | `Events/SqsTargetMessageGroupIdJsonPathResolvesPerEvent.cs` |
| `events.start-replay-duplicate-name-rejected` | `4df2823` | ported | `Events/StartReplayDuplicateNameRejected.cs` |
| `events.start-replay-end-time-before-start-rejected` | `4df2823` | ported | `Events/StartReplayEndTimeBeforeStartRejected.cs` |
| `events.start-replay-invalid-source-rejected` | `4df2823` | ported | `Events/StartReplayInvalidSourceRejected.cs` |
| `events.suffix-compares-code-points-without-unicode-normalisation` | `f50b34c` | ported | `Events/SuffixComparesCodePointsWithoutUnicodeNormalisation.cs` |
| `events.suffix-matches-any-array-element-any-listed-operand-and-the-whole-value` | `5861b92` | known gap: EmulatorBudget | `Events/SuffixMatchesAnyArrayElementAnyListedOperandAndTheWholeValue.cs` |
| `events.suffix-never-matches-non-string-values-or-near-miss-strings` | `5861b92` | known gap: EmulatorBudget | `Events/SuffixNeverMatchesNonStringValuesOrNearMissStrings.cs` |
| `events.suffix-operand-that-is-not-a-string-rejected-and-no-rule-created` | `f50b34c` | ported | `Events/SuffixOperandThatIsNotAStringRejectedAndNoRuleCreated.cs` |
| `events.suffix-rule-matches-only-string-values-and-array-elements-ending-in-the-operand` | `5861b92` | ported | `Events/SuffixRuleMatchesOnlyStringValuesAndArrayElementsEndingInTheOperand.cs` |
| `events.system-tag-keys-rejected-on-event-bus-and-tags-unchanged` | `4df2823` | ported | `Events/SystemTagKeysRejectedOnEventBusAndTagsUnchanged.cs` |
| `events.tag-list-untag-roundtrip` | `4df2823` | ported | `Events/TagListUntagRoundtrip.cs` |
| `events.tag-nonexistent-resource-fails` | `4df2823` | ported | `Events/TagNonexistentResourceFails.cs` |
| `events.test-event-pattern-anything-but-exclusion-forms` | `4df2823` | ported | `Events/TestEventPatternAnythingButExclusionForms.cs` |
| `events.test-event-pattern-anything-but-mixed-string-number-list-rejected` | `4df2823` | ported | `Events/TestEventPatternAnythingButMixedStringNumberListRejected.cs` |
| `events.test-event-pattern-anything-but-nested-suffix-equals-ignore-case-and-wildcard-forms` | `4df2823` | ported | `Events/TestEventPatternAnythingButNestedSuffixEqualsIgnoreCaseAndWildcardForms.cs` |
| `events.test-event-pattern-anything-but-null-boolean-empty-and-unsupported-operands-rejected` | `f50b34c` | ported | `Events/TestEventPatternAnythingButNullBooleanEmptyAndUnsupportedOperandsRejected.cs` |
| `events.test-event-pattern-anything-but-on-envelope-fields-and-any-escaping-resource` | `f50b34c` | ported | `Events/TestEventPatternAnythingButOnEnvelopeFieldsAndAnyEscapingResource.cs` |
| `events.test-event-pattern-anything-but-over-array-valued-field-admits-any-escaping-element` | `4df2823` | ported | `Events/TestEventPatternAnythingButOverArrayValuedFieldAdmitsAnyEscapingElement.cs` |
| `events.test-event-pattern-cidr-by-json-type-of-the-event-value` | `5861b92` | ported | `Events/TestEventPatternCidrByJsonTypeOfTheEventValue.cs` |
| `events.test-event-pattern-cidr-mask-past-address-width-rejected-beside-zero-and-one-bit-masks` | `f50b34c` | ported | `Events/TestEventPatternCidrMaskPastAddressWidthRejectedBesideZeroAndOneBitMasks.cs` |
| `events.test-event-pattern-cidr-matcher-boundaries` | `4df2823` | ported | `Events/TestEventPatternCidrMatcherBoundaries.cs` |
| `events.test-event-pattern-cidr-misses-addresses-beside-an-ipv6-prefix` | `5861b92` | ported | `Events/TestEventPatternCidrMissesAddressesBesideAnIpv6Prefix.cs` |
| `events.test-event-pattern-cidr-misses-decorated-spellings-of-an-inside-host` | `f50b34c` | ported | `Events/TestEventPatternCidrMissesDecoratedSpellingsOfAnInsideHost.cs` |
| `events.test-event-pattern-cidr-operand-masks-its-host-bits` | `abd0811` | ported | `Events/TestEventPatternCidrOperandMasksItsHostBits.cs` |
| `events.test-event-pattern-envelope-required-fields-and-parseable-time` | `4df2823` | ported | `Events/TestEventPatternEnvelopeRequiredFieldsAndParseableTime.cs` |
| `events.test-event-pattern-equals-ignore-case-matches-every-casing-of-its-operand` | `5861b92` | ported | `Events/TestEventPatternEqualsIgnoreCaseMatchesEveryCasingOfItsOperand.cs` |
| `events.test-event-pattern-equals-ignore-case-matches-source-resources-and-or-branches` | `f50b34c` | ported | `Events/TestEventPatternEqualsIgnoreCaseMatchesSourceResourcesAndOrBranches.cs` |
| `events.test-event-pattern-equals-ignore-case-misses-absent-object-and-misplaced-fields` | `f50b34c` | ported | `Events/TestEventPatternEqualsIgnoreCaseMissesAbsentObjectAndMisplacedFields.cs` |
| `events.test-event-pattern-exact-value-case-and-type-sensitivity` | `4df2823` | ported | `Events/TestEventPatternExactValueCaseAndTypeSensitivity.cs` |
| `events.test-event-pattern-exists-and-null-vs-empty-string` | `4df2823` | ported | `Events/TestEventPatternExistsAndNullVsEmptyString.cs` |
| `events.test-event-pattern-exists-false-matches-when-an-intermediate-parent-is-missing` | `4df2823` | ported | `Events/TestEventPatternExistsFalseMatchesWhenAnIntermediateParentIsMissing.cs` |
| `events.test-event-pattern-exists-finds-a-leaf-in-any-element-of-a-mixed-array` | `f50b34c` | ported | `Events/TestEventPatternExistsFindsALeafInAnyElementOfAMixedArray.cs` |
| `events.test-event-pattern-exists-treats-every-object-leaf-and-the-empty-array-as-absent` | `4df2823` | ported | `Events/TestEventPatternExistsTreatsEveryObjectLeafAndTheEmptyArrayAsAbsent.cs` |
| `events.test-event-pattern-invalid-fails` | `4df2823` | ported | `Events/TestEventPatternInvalidFails.cs` |
| `events.test-event-pattern-malformed-operator-rejection` | `4df2823` | ported | `Events/TestEventPatternMalformedOperatorRejection.cs` |
| `events.test-event-pattern-match` | `4df2823` | ported | `Events/TestEventPatternMatch.cs` |
| `events.test-event-pattern-match-and-mismatch` | `4df2823` | ported | `Events/TestEventPatternMatchAndMismatch.cs` |
| `events.test-event-pattern-multiple-filters-in-one-list-are-or-joined` | `4df2823` | ported | `Events/TestEventPatternMultipleFiltersInOneListAreOrJoined.cs` |
| `events.test-event-pattern-numeric-one-sided-comparators-miss-their-open-bound-and-absent-fields` | `f50b34c` | ported | `Events/TestEventPatternNumericOneSidedComparatorsMissTheirOpenBoundAndAbsentFields.cs` |
| `events.test-event-pattern-numeric-range-boundaries` | `4df2823` | ported | `Events/TestEventPatternNumericRangeBoundaries.cs` |
| `events.test-event-pattern-numeric-range-misses-outside-values-and-non-numbers` | `5861b92` | ported | `Events/TestEventPatternNumericRangeMissesOutsideValuesAndNonNumbers.cs` |
| `events.test-event-pattern-numeric-rejects-non-numeric-json-values-and-degenerate-ranges` | `4df2823` | ported | `Events/TestEventPatternNumericRejectsNonNumericJsonValuesAndDegenerateRanges.cs` |
| `events.test-event-pattern-numeric-skips-an-event-number-no-double-represents` | `abd0811` | ported | `Events/TestEventPatternNumericSkipsAnEventNumberNoDoubleRepresents.cs` |
| `events.test-event-pattern-or-and-semantics-across-keys-and-arrays` | `4df2823` | ported | `Events/TestEventPatternOrAndSemanticsAcrossKeysAndArrays.cs` |
| `events.test-event-pattern-string-content-filters` | `4df2823` | ported | `Events/TestEventPatternStringContentFilters.cs` |
| `events.test-event-pattern-suffix-matches-envelope-fields-and-an-empty-operand-matches-every-string` | `f50b34c` | ported | `Events/TestEventPatternSuffixMatchesEnvelopeFieldsAndAnEmptyOperandMatchesEveryString.cs` |
| `events.test-event-pattern-wildcard-misses-values-its-literals-do-not-anchor` | `5861b92` | ported | `Events/TestEventPatternWildcardMissesValuesItsLiteralsDoNotAnchor.cs` |
| `events.twelve-rules-matching-one-event-each-deliver-their-own-copy-and-a-near-miss-rule-none` | `4df2823` | ported | `Events/TwelveRulesMatchingOneEventEachDeliverTheirOwnCopyAndANearMissRuleNone.cs` |
| `events.untagging-the-keys-just-tagged-restores-the-rule-tags-set-at-creation` | `5861b92` | ported | `Events/UntaggingTheKeysJustTaggedRestoresTheRuleTagsSetAtCreation.cs` |
| `events.update-archive-event-pattern-governs-what-is-archived-afterwards` | `4df2823` | ported | `Events/UpdateArchiveEventPatternGovernsWhatIsArchivedAfterwards.cs` |
| `events.update-archive-pattern-is-mirrored-into-its-managed-rule-and-delete-removes-it` | `4df2823` | ported | `Events/UpdateArchivePatternIsMirroredIntoItsManagedRuleAndDeleteRemovesIt.cs` |
| `events.update-archive-round-trips-fields-and-rejects-bad-pattern-and-unknown-name` | `abd0811` | ported | `Events/UpdateArchiveRoundTripsFieldsAndRejectsBadPatternAndUnknownName.cs` |
| `events.update-connection-authorization-type` | `4df2823` | ported | `Events/UpdateConnectionAuthorizationType.cs` |
| `events.update-connection-malformed-kms-key-identifier-rejected` | `abd0811` | ported | `Events/UpdateConnectionMalformedKmsKeyIdentifierRejected.cs` |
| `events.update-endpoint-changes-routing-config` | `4df2823` | ported | `Events/UpdateEndpointChangesRoutingConfig.cs` |
| `events.update-endpoint-nonexistent-not-found` | `4df2823` | ported | `Events/UpdateEndpointNonexistentNotFound.cs` |
| `events.update-event-bus-partial-update-agrees-across-every-read-surface` | `4df2823` | ported | `Events/UpdateEventBusPartialUpdateAgreesAcrossEveryReadSurface.cs` |
| `events.update-event-bus-policy-enforced-on-put-events` | `4df2823` | ported | `Events/UpdateEventBusPolicyEnforcedOnPutEvents.cs` |
| `events.wildcard-archive-keeps-events-whose-object-array-leaf-the-glob-spans` | `f50b34c` | ported | `Events/WildcardArchiveKeepsEventsWhoseObjectArrayLeafTheGlobSpans.cs` |
| `events.wildcard-literals-between-stars-must-not-overlap-to-match` | `f50b34c` | ported | `Events/WildcardLiteralsBetweenStarsMustNotOverlapToMatch.cs` |
| `events.wildcard-never-delivers-a-number-null-or-boolean-only-string-values` | `5861b92` | ported | `Events/WildcardNeverDeliversANumberNullOrBooleanOnlyStringValues.cs` |
| `events.wildcard-on-detail-type-and-resources-delivers-only-events-the-glob-spans` | `5861b92` | ported | `Events/WildcardOnDetailTypeAndResourcesDeliversOnlyEventsTheGlobSpans.cs` |

## behavioral/events__iam__lambda__sqs

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `events__iam__lambda__sqs.eventbridge-rule-no-permission-to-invoke-lambda` | `4df2823` | not ported | Lambda targets |

## behavioral/events__iam__sns__sqs__sts

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `events__iam__sns__sqs__sts.put-targets-target-arn-condition-restricts-to-sqs` | `4df2823` | ported | `EventsIamSnsSqsSts/PutTargetsTargetArnConditionRestrictsToSqs.cs` |

## behavioral/events__iam__sqs__stepfunctions

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `events__iam__sqs__stepfunctions.xsvc-iam-3-events-role-starts-sfn-execution-with-the-event-as-input` | `4df2823` | not ported | Step Functions targets |
| `events__iam__sqs__stepfunctions.xsvc-iam-3-role-without-events-trust-rejected-at-delivery-failed-to-assume-role` | `4df2823` | not ported | Step Functions targets |
| `events__iam__sqs__stepfunctions.xsvc-iam-3-role-without-start-execution-denied-dead-letters-and-counts-failed-invocations` | `4df2823` | not ported | Step Functions targets |

## behavioral/events__iam__sts

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `events__iam__sts.put-rule-arn-as-policy-resource-admits-its-rule-and-denies-a-sibling` | `f50b34c` | ported | `EventsIamSts/PutRuleArnAsPolicyResourceAdmitsItsRuleAndDeniesASibling.cs` |
| `events__iam__sts.put-rule-source-conditions-gate-the-event-pattern` | `4df2823` | ported | `EventsIamSts/PutRuleSourceConditionsGateTheEventPattern.cs` |
| `events__iam__sts.put-targets-role-arn-without-pass-role-rejected` | `5861b92` | ported | `EventsIamSts/PutTargetsRoleArnWithoutPassRoleRejected.cs` |

## behavioral/events__sqs

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `events__sqs.api-destination-timeout-retries-are-bounded-by-maximum-retry-attempts` | `4df2823` | ported | `EventsSqs/ApiDestinationTimeoutRetriesAreBoundedByMaximumRetryAttempts.cs` |
| `events__sqs.bus-to-bus-forwarding-happens-once-and-preserves-the-envelope` | `4df2823` | ported | `EventsSqs/BusToBusForwardingHappensOnceAndPreservesTheEnvelope.cs` |
| `events__sqs.custom-bus-fanout-is-at-least-once-and-order-independent` | `4df2823` | ported | `EventsSqs/CustomBusFanoutIsAtLeastOnceAndOrderIndependent.cs` |
| `events__sqs.deleted-rule-stops-delivering-while-a-sibling-rule-on-the-same-pattern-keeps-delivering` | `5861b92` | known gap: EmulatorBudget | `EventsSqs/DeletedRuleStopsDeliveringWhileASiblingRuleOnTheSamePatternKeepsDelivering.cs` |
| `events__sqs.enable-rule-direct-call-resumes-delivery` | `4df2823` | ported | `EventsSqs/EnableRuleDirectCallResumesDelivery.cs` |
| `events__sqs.eventbridge-anything-but-matcher-excludes-not-delivered` | `4df2823` | ported | `EventsSqs/EventbridgeAnythingButMatcherExcludesNotDelivered.cs` |
| `events__sqs.eventbridge-disabled-rule-not-delivered` | `4df2823` | ported | `EventsSqs/EventbridgeDisabledRuleNotDelivered.cs` |
| `events__sqs.eventbridge-input-transformer-missing-path-not-delivered` | `4df2823` | ported | `EventsSqs/EventbridgeInputTransformerMissingPathNotDelivered.cs` |
| `events__sqs.eventbridge-numeric-matcher-below-threshold-not-delivered` | `4df2823` | ported | `EventsSqs/EventbridgeNumericMatcherBelowThresholdNotDelivered.cs` |
| `events__sqs.eventbridge-putevents-partial-batch-delivers-valid-entry-only` | `4df2823` | ported | `EventsSqs/EventbridgePuteventsPartialBatchDeliversValidEntryOnly.cs` |
| `events__sqs.eventbridge-wrong-event-bus-not-delivered` | `4df2823` | ported | `EventsSqs/EventbridgeWrongEventBusNotDelivered.cs` |
| `events__sqs.events-archive-replay-does-not-redeliver-to-a-rule-outside-filter-arns` | `4df2823` | ported | `EventsSqs/EventsArchiveReplayDoesNotRedeliverToARuleOutsideFilterArns.cs` |
| `events__sqs.events-archive-replay-reaches-a-rule-created-after-the-events-were-archived` | `4df2823` | ported | `EventsSqs/EventsArchiveReplayReachesARuleCreatedAfterTheEventsWereArchived.cs` |
| `events__sqs.events-archive-replay-rule-matching-replay-name-exists-false-is-not-redelivered` | `4df2823` | known gap: EmulatorBudget | `EventsSqs/EventsArchiveReplayRuleMatchingReplayNameExistsFalseIsNotRedelivered.cs` |
| `events__sqs.events-bus-policy-explicit-deny-rejects-entire-putevents-batch` | `4df2823` | ported | `EventsSqs/EventsBusPolicyExplicitDenyRejectsEntirePuteventsBatch.cs` |
| `events__sqs.events-cidr-ipv4-block-withholds-an-inside-address-written-with-a-port-length-or-mapping` | `f50b34c` | ported | `EventsSqs/EventsCidrIpv4BlockWithholdsAnInsideAddressWrittenWithAPortLengthOrMapping.cs` |
| `events__sqs.events-cidr-on-a-key-inside-an-array-of-objects-delivers-when-any-element-is-inside` | `f50b34c` | ported | `EventsSqs/EventsCidrOnAKeyInsideAnArrayOfObjectsDeliversWhenAnyElementIsInside.cs` |
| `events__sqs.events-concurrent-putevents-every-event-reaches-the-target` | `4df2823` | ported | `EventsSqs/EventsConcurrentPuteventsEveryEventReachesTheTarget.cs` |
| `events__sqs.events-delivery-and-failure-conflicting-input-and-input-path-rejected` | `4df2823` | ported | `EventsSqs/EventsDeliveryAndFailureConflictingInputAndInputPathRejected.cs` |
| `events__sqs.events-delivery-and-failure-deleted-queue-target-dead-letters-no-resource-while-sibling-delivers` | `4df2823` | ported | `EventsSqs/EventsDeliveryAndFailureDeletedQueueTargetDeadLettersNoResourceWhileSiblingDelivers.cs` |
| `events__sqs.events-delivery-and-failure-input-transformer-reserved-variables-resolve-to-rule-and-event` | `4df2823` | ported | `EventsSqs/EventsDeliveryAndFailureInputTransformerReservedVariablesResolveToRuleAndEvent.cs` |
| `events__sqs.events-delivery-and-failure-input-transformer-substitution-forms-render-exactly` | `4df2823` | ported | `EventsSqs/EventsDeliveryAndFailureInputTransformerSubstitutionFormsRenderExactly.cs` |
| `events__sqs.events-delivery-and-failure-object-in-quoted-template-string-dead-letters-as-invalid-json` | `4df2823` | ported | `EventsSqs/EventsDeliveryAndFailureObjectInQuotedTemplateStringDeadLettersAsInvalidJson.cs` |
| `events__sqs.events-delivery-and-failure-static-input-and-input-path-replace-the-event` | `4df2823` | ported | `EventsSqs/EventsDeliveryAndFailureStaticInputAndInputPathReplaceTheEvent.cs` |
| `events__sqs.events-delivery-and-failure-unquoted-plain-text-template-rejected` | `4df2823` | ported | `EventsSqs/EventsDeliveryAndFailureUnquotedPlainTextTemplateRejected.cs` |
| `events__sqs.events-equals-ignore-case-matches-the-detail-type-and-any-array-element` | `5861b92` | ported | `EventsSqs/EventsEqualsIgnoreCaseMatchesTheDetailTypeAndAnyArrayElement.cs` |
| `events__sqs.events-equals-ignore-case-withholds-booleans-numbers-and-padded-strings` | `5861b92` | ported | `EventsSqs/EventsEqualsIgnoreCaseWithholdsBooleansNumbersAndPaddedStrings.cs` |
| `events__sqs.events-equals-ignore-case-withholds-non-ascii-values-outside-each-letters-own-case-forms` | `f50b34c` | ported | `EventsSqs/EventsEqualsIgnoreCaseWithholdsNonAsciiValuesOutsideEachLettersOwnCaseForms.cs` |
| `events__sqs.events-long-and-pattern-withholds-events-missing-only-its-last-field` | `5861b92` | ported | `EventsSqs/EventsLongAndPatternWithholdsEventsMissingOnlyItsLastField.cs` |
| `events__sqs.events-nested-or-under-detail-delivers-an-event-matching-any-branch` | `5861b92` | ported | `EventsSqs/EventsNestedOrUnderDetailDeliversAnEventMatchingAnyBranch.cs` |
| `events__sqs.events-null-matcher-on-a-leaf-inside-an-array-of-objects-delivers-when-any-element-holds-null` | `f50b34c` | ported | `EventsSqs/EventsNullMatcherOnALeafInsideAnArrayOfObjectsDeliversWhenAnyElementHoldsNull.cs` |
| `events__sqs.events-null-pattern-on-a-nested-leaf-withholds-falsy-values-and-a-null-parent` | `5861b92` | ported | `EventsSqs/EventsNullPatternOnANestedLeafWithholdsFalsyValuesAndANullParent.cs` |
| `events__sqs.events-or-branch-null-matcher-withholds-events-whose-leaf-is-absent-or-not-null` | `f50b34c` | ported | `EventsSqs/EventsOrBranchNullMatcherWithholdsEventsWhoseLeafIsAbsentOrNotNull.cs` |
| `events__sqs.events-pattern-anything-but-list-forms-deliver-only-events-escaping-every-operand` | `abd0811` | ported | `EventsSqs/EventsPatternAnythingButListFormsDeliverOnlyEventsEscapingEveryOperand.cs` |
| `events__sqs.events-pattern-cidr-withholds-an-address-list-with-no-member-inside-the-block` | `5861b92` | ported | `EventsSqs/EventsPatternCidrWithholdsAnAddressListWithNoMemberInsideTheBlock.cs` |
| `events__sqs.events-pattern-dotted-keys-deliver-the-nested-path-they-spell` | `abd0811` | ported | `EventsSqs/EventsPatternDottedKeysDeliverTheNestedPathTheySpell.cs` |
| `events__sqs.events-pattern-empty-string-operands-deliver-strings-only` | `abd0811` | ported | `EventsSqs/EventsPatternEmptyStringOperandsDeliverStringsOnly.cs` |
| `events__sqs.events-pattern-language-anything-but-excludes-values-and-never-matches-absence` | `4df2823` | ported | `EventsSqs/EventsPatternLanguageAnythingButExcludesValuesAndNeverMatchesAbsence.cs` |
| `events__sqs.events-pattern-language-array-field-matches-if-any-element-matches` | `4df2823` | ported | `EventsSqs/EventsPatternLanguageArrayFieldMatchesIfAnyElementMatches.cs` |
| `events__sqs.events-pattern-language-cidr-matches-addresses-inside-the-block-only` | `4df2823` | ported | `EventsSqs/EventsPatternLanguageCidrMatchesAddressesInsideTheBlockOnly.cs` |
| `events__sqs.events-pattern-language-content-filter-combined-with-a-second-key-rejected` | `4df2823` | ported | `EventsSqs/EventsPatternLanguageContentFilterCombinedWithASecondKeyRejected.cs` |
| `events__sqs.events-pattern-language-equals-ignore-case-folds-case-but-not-length` | `4df2823` | ported | `EventsSqs/EventsPatternLanguageEqualsIgnoreCaseFoldsCaseButNotLength.cs` |
| `events__sqs.events-pattern-language-exists-false-does-not-match-a-present-null-field` | `4df2823` | ported | `EventsSqs/EventsPatternLanguageExistsFalseDoesNotMatchAPresentNullField.cs` |
| `events__sqs.events-pattern-language-exists-tests-leaf-presence-not-truthiness` | `4df2823` | ported | `EventsSqs/EventsPatternLanguageExistsTestsLeafPresenceNotTruthiness.cs` |
| `events__sqs.events-pattern-language-malformed-pattern-update-rejected-and-live-rule-keeps-matching` | `4df2823` | ported | `EventsSqs/EventsPatternLanguageMalformedPatternUpdateRejectedAndLiveRuleKeepsMatching.cs` |
| `events__sqs.events-pattern-language-nested-object-pattern-matches-the-leaf-path` | `4df2823` | ported | `EventsSqs/EventsPatternLanguageNestedObjectPatternMatchesTheLeafPath.cs` |
| `events__sqs.events-pattern-language-numeric-comparators-and-range-honour-their-boundaries` | `4df2823` | ported | `EventsSqs/EventsPatternLanguageNumericComparatorsAndRangeHonourTheirBoundaries.cs` |
| `events__sqs.events-pattern-language-pattern-value-list-is-an-or` | `4df2823` | ported | `EventsSqs/EventsPatternLanguagePatternValueListIsAnOr.cs` |
| `events__sqs.events-pattern-language-prefix-matches-only-a-leading-substring` | `4df2823` | ported | `EventsSqs/EventsPatternLanguagePrefixMatchesOnlyALeadingSubstring.cs` |
| `events__sqs.events-pattern-language-suffix-matches-only-a-trailing-substring` | `4df2823` | ported | `EventsSqs/EventsPatternLanguageSuffixMatchesOnlyATrailingSubstring.cs` |
| `events__sqs.events-pattern-language-top-level-or-matches-any-branch-and-ands-with-siblings` | `4df2823` | ported | `EventsSqs/EventsPatternLanguageTopLevelOrMatchesAnyBranchAndAndsWithSiblings.cs` |
| `events__sqs.events-pattern-language-two-keys-in-one-object-are-an-and` | `4df2823` | ported | `EventsSqs/EventsPatternLanguageTwoKeysInOneObjectAreAnAnd.cs` |
| `events__sqs.events-pattern-language-wildcard-star-spans-any-run-including-slashes` | `4df2823` | ported | `EventsSqs/EventsPatternLanguageWildcardStarSpansAnyRunIncludingSlashes.cs` |
| `events__sqs.events-pattern-language-wrong-type-field-does-not-match-and-does-not-error` | `4df2823` | ported | `EventsSqs/EventsPatternLanguageWrongTypeFieldDoesNotMatchAndDoesNotError.cs` |
| `events__sqs.events-pattern-null-beside-a-string-operand-delivers-either-value-but-not-absence` | `5861b92` | ported | `EventsSqs/EventsPatternNullBesideAStringOperandDeliversEitherValueButNotAbsence.cs` |
| `events__sqs.events-pattern-prefix-never-delivers-a-number-or-container-whose-digits-start-with-it` | `5861b92` | ported | `EventsSqs/EventsPatternPrefixNeverDeliversANumberOrContainerWhoseDigitsStartWithIt.cs` |
| `events__sqs.events-pattern-prefix-on-resources-delivers-only-an-element-starting-with-it` | `5861b92` | ported | `EventsSqs/EventsPatternPrefixOnResourcesDeliversOnlyAnElementStartingWithIt.cs` |
| `events__sqs.events-pattern-wildcard-escapes-deliver-only-the-literal-star-and-backslash` | `abd0811` | ported | `EventsSqs/EventsPatternWildcardEscapesDeliverOnlyTheLiteralStarAndBackslash.cs` |
| `events__sqs.events-pattern-wildcard-on-an-array-field-delivers-when-one-element-fits` | `5861b92` | ported | `EventsSqs/EventsPatternWildcardOnAnArrayFieldDeliversWhenOneElementFits.cs` |
| `events__sqs.events-prefix-non-ascii-operand-delivers-only-values-beginning-with-its-code-points` | `f50b34c` | ported | `EventsSqs/EventsPrefixNonAsciiOperandDeliversOnlyValuesBeginningWithItsCodePoints.cs` |
| `events__sqs.events-prefix-on-the-stamped-region-withholds-events-when-the-operand-does-not-lead-it` | `f50b34c` | ported | `EventsSqs/EventsPrefixOnTheStampedRegionWithholdsEventsWhenTheOperandDoesNotLeadIt.cs` |
| `events__sqs.events-put-rule-invalid-wildcard-escape-rejected-and-the-live-rule-keeps-matching` | `abd0811` | ported | `EventsSqs/EventsPutRuleInvalidWildcardEscapeRejectedAndTheLiveRuleKeepsMatching.cs` |
| `events__sqs.events-put-rule-numeric-cidr-operand-rejected-and-the-live-rule-keeps-matching` | `abd0811` | ported | `EventsSqs/EventsPutRuleNumericCidrOperandRejectedAndTheLiveRuleKeepsMatching.cs` |
| `events__sqs.events-rate-schedule-fires-repeatedly-with-the-configured-period` | `4df2823` | ported | `EventsSqs/EventsRateScheduleFiresRepeatedlyWithTheConfiguredPeriod.cs` |
| `events__sqs.events-replay-redelivers-only-the-archived-events-inside-the-window` | `4df2823` | ported | `EventsSqs/EventsReplayRedeliversOnlyTheArchivedEventsInsideTheWindow.cs` |
| `events__sqs.events-rule-anything-but-string-list-delivers-every-other-value` | `5861b92` | ported | `EventsSqs/EventsRuleAnythingButStringListDeliversEveryOtherValue.cs` |
| `events__sqs.events-rule-cidr-list-delivers-only-addresses-inside-either-block` | `5861b92` | ported | `EventsSqs/EventsRuleCidrListDeliversOnlyAddressesInsideEitherBlock.cs` |
| `events__sqs.events-rule-equals-ignore-case-withholds-values-that-differ-beyond-case` | `5861b92` | ported | `EventsSqs/EventsRuleEqualsIgnoreCaseWithholdsValuesThatDifferBeyondCase.cs` |
| `events__sqs.events-rule-prefix-matches-only-string-values-of-each-json-type` | `5861b92` | ported | `EventsSqs/EventsRulePrefixMatchesOnlyStringValuesOfEachJsonType.cs` |
| `events__sqs.events-rule-prefix-withholds-values-that-do-not-start-with-it` | `5861b92` | ported | `EventsSqs/EventsRulePrefixWithholdsValuesThatDoNotStartWithIt.cs` |
| `events__sqs.events-suffix-on-resources-delivers-an-event-when-any-listed-arn-ends-with-it` | `f50b34c` | ported | `EventsSqs/EventsSuffixOnResourcesDeliversAnEventWhenAnyListedArnEndsWithIt.cs` |
| `events__sqs.events-suffix-withholds-numbers-unmatched-arrays-and-trailing-whitespace` | `5861b92` | ported | `EventsSqs/EventsSuffixWithholdsNumbersUnmatchedArraysAndTrailingWhitespace.cs` |
| `events__sqs.events-test-event-pattern-verdicts-agree-with-real-delivery` | `4df2823` | ported | `EventsSqs/EventsTestEventPatternVerdictsAgreeWithRealDelivery.cs` |
| `events__sqs.events-top-level-or-across-source-and-detail-type-delivers-an-event-matching-either-envelope-field` | `f50b34c` | ported | `EventsSqs/EventsTopLevelOrAcrossSourceAndDetailTypeDeliversAnEventMatchingEitherEnvelopeField.cs` |
| `events__sqs.exists-false-pattern-withholds-events-that-carry-the-leaf` | `5861b92` | ported | `EventsSqs/ExistsFalsePatternWithholdsEventsThatCarryTheLeaf.cs` |
| `events__sqs.exists-true-pattern-delivers-only-events-carrying-the-leaf` | `5861b92` | ported | `EventsSqs/ExistsTruePatternDeliversOnlyEventsCarryingTheLeaf.cs` |
| `events__sqs.fair-queue-target-carries-the-configured-message-group-id` | `5861b92` | ported | `EventsSqs/FairQueueTargetCarriesTheConfiguredMessageGroupId.cs` |
| `events__sqs.fifo-queue-target-deduplication-id-is-the-sha256-of-the-delivered-envelope` | `5861b92` | ported | `EventsSqs/FifoQueueTargetDeduplicationIdIsTheSha256OfTheDeliveredEnvelope.cs` |
| `events__sqs.fifo-target-empty-message-group-id-rejected` | `5861b92` | ported | `EventsSqs/FifoTargetEmptyMessageGroupIdRejected.cs` |
| `events__sqs.fifo-target-with-constant-input-delivers-repeated-events-once` | `5861b92` | ported | `EventsSqs/FifoTargetWithConstantInputDeliversRepeatedEventsOnce.cs` |
| `events__sqs.input-paths-map-key-over-256-characters-rejected` | `5861b92` | ported | `EventsSqs/InputPathsMapKeyOver256CharactersRejected.cs` |
| `events__sqs.input-paths-map-over-one-hundred-entries-rejected-while-one-hundred-render-into-the-message` | `5861b92` | ported | `EventsSqs/InputPathsMapOverOneHundredEntriesRejectedWhileOneHundredRenderIntoTheMessage.cs` |
| `events__sqs.input-paths-map-value-over-256-rejected-and-256-delivers` | `5861b92` | ported | `EventsSqs/InputPathsMapValueOver256RejectedAnd256Delivers.cs` |
| `events__sqs.input-template-of-8192-characters-delivers-rendered-and-8193-rejected` | `5861b92` | ported | `EventsSqs/InputTemplateOf8192CharactersDeliversRenderedAnd8193Rejected.cs` |
| `events__sqs.input-template-placeholder-is-never-rendered-as-an-object-key` | `5861b92` | ported | `EventsSqs/InputTemplatePlaceholderIsNeverRenderedAsAnObjectKey.cs` |
| `events__sqs.list-rule-names-by-target-arn-over-1600-characters-rejected` | `5861b92` | ported | `EventsSqs/ListRuleNamesByTargetArnOver1600CharactersRejected.cs` |
| `events__sqs.new-queue-has-no-policy-until-a-rule-scoped-one-admits-delivery` | `5861b92` | ported | `EventsSqs/NewQueueHasNoPolicyUntilARuleScopedOneAdmitsDelivery.cs` |
| `events__sqs.non-matching-event-pattern-delivers-nothing-to-its-target` | `4df2823` | ported | `EventsSqs/NonMatchingEventPatternDeliversNothingToItsTarget.cs` |
| `events__sqs.or-of-anything-but-branches-withholds-only-events-every-branch-excludes` | `8105249` | ported | `EventsSqs/OrOfAnythingButBranchesWithholdsOnlyEventsEveryBranchExcludes.cs` |
| `events__sqs.or-pattern-withholds-events-matching-no-branch` | `5861b92` | ported | `EventsSqs/OrPatternWithholdsEventsMatchingNoBranch.cs` |
| `events__sqs.put-events-batch-entries-route-each-to-its-own-bus` | `4df2823` | ported | `EventsSqs/PutEventsBatchEntriesRouteEachToItsOwnBus.cs` |
| `events__sqs.put-events-batch-whose-every-entry-fails-still-returns-http-200` | `5861b92` | ported | `EventsSqs/PutEventsBatchWhoseEveryEntryFailsStillReturnsHttp200.cs` |
| `events__sqs.put-events-detail-type-limit-counts-characters-not-utf8-bytes-rejected` | `5861b92` | ported | `EventsSqs/PutEventsDetailTypeLimitCountsCharactersNotUtf8BytesRejected.cs` |
| `events__sqs.put-events-entry-event-bus-name-with-slash-rejected` | `5861b92` | ported | `EventsSqs/PutEventsEntryEventBusNameWithSlashRejected.cs` |
| `events__sqs.put-events-entry-naming-an-absent-bus-is-accepted-with-an-event-id-and-creates-no-bus` | `5861b92` | ported | `EventsSqs/PutEventsEntryNamingAnAbsentBusIsAcceptedWithAnEventIdAndCreatesNoBus.cs` |
| `events__sqs.put-events-entry-past-256-kib-is-accepted-and-delivered-whole` | `5861b92` | ported | `EventsSqs/PutEventsEntryPast256KibIsAcceptedAndDeliveredWhole.cs` |
| `events__sqs.put-events-failed-entry-count-matches-the-entries-the-consumer-never-receives` | `5861b92` | ported | `EventsSqs/PutEventsFailedEntryCountMatchesTheEntriesTheConsumerNeverReceives.cs` |
| `events__sqs.put-events-request-size-accounting-is-additive-and-time-costs-fourteen-bytes` | `4df2823` | ported | `EventsSqs/PutEventsRequestSizeAccountingIsAdditiveAndTimeCostsFourteenBytes.cs` |
| `events__sqs.put-events-resource-over-2048-characters-rejected` | `5861b92` | ported | `EventsSqs/PutEventsResourceOver2048CharactersRejected.cs` |
| `events__sqs.put-events-size-limit-counts-utf8-bytes-so-one-more-accented-char-is-rejected` | `5861b92` | ported | `EventsSqs/PutEventsSizeLimitCountsUtf8BytesSoOneMoreAccentedCharIsRejected.cs` |
| `events__sqs.put-events-time-resources-and-event-id-carried-into-the-delivered-envelope` | `4df2823` | ported | `EventsSqs/PutEventsTimeResourcesAndEventIdCarriedIntoTheDeliveredEnvelope.cs` |
| `events__sqs.put-events-trace-header-into-archived-bus-absent-on-replay` | `4df2823` | ported | `EventsSqs/PutEventsTraceHeaderIntoArchivedBusAbsentOnReplay.cs` |
| `events__sqs.put-rule-or-given-an-object-rejected-while-the-array-form-delivers` | `8105249` | ported | `EventsSqs/PutRuleOrGivenAnObjectRejectedWhileTheArrayFormDelivers.cs` |
| `events__sqs.put-rule-pattern-update-reroutes-delivery-and-keeps-targets` | `4df2823` | ported | `EventsSqs/PutRulePatternUpdateReroutesDeliveryAndKeepsTargets.cs` |
| `events__sqs.put-rule-update-omitting-state-re-enables-a-disabled-rule` | `4df2823` | ported | `EventsSqs/PutRuleUpdateOmittingStateReEnablesADisabledRule.cs` |
| `events__sqs.put-targets-fifo-queue-without-message-group-id-rejected` | `5861b92` | ported | `EventsSqs/PutTargetsFifoQueueWithoutMessageGroupIdRejected.cs` |
| `events__sqs.put-targets-input-over-8192-chars-rejected-while-8192-is-delivered-verbatim` | `5861b92` | ported | `EventsSqs/PutTargetsInputOver8192CharsRejectedWhile8192IsDeliveredVerbatim.cs` |
| `events__sqs.put-targets-input-path-over-256-chars-rejected` | `5861b92` | ported | `EventsSqs/PutTargetsInputPathOver256CharsRejected.cs` |
| `events__sqs.put-targets-input-paths-map-key-outside-pattern-rejected` | `5861b92` | ported | `EventsSqs/PutTargetsInputPathsMapKeyOutsidePatternRejected.cs` |
| `events__sqs.put-targets-input-paths-map-over-100-entries-rejected` | `5861b92` | ported | `EventsSqs/PutTargetsInputPathsMapOver100EntriesRejected.cs` |
| `events__sqs.put-targets-message-group-id-over-one-hundred-characters-rejected` | `5861b92` | ported | `EventsSqs/PutTargetsMessageGroupIdOverOneHundredCharactersRejected.cs` |
| `events__sqs.put-targets-same-id-upsert-moves-delivery-to-the-new-queue` | `4df2823` | ported | `EventsSqs/PutTargetsSameIdUpsertMovesDeliveryToTheNewQueue.cs` |
| `events__sqs.put-targets-upsert-with-invalid-input-rejected-and-live-target-keeps-delivering` | `4df2823` | ported | `EventsSqs/PutTargetsUpsertWithInvalidInputRejectedAndLiveTargetKeepsDelivering.cs` |
| `events__sqs.remove-one-of-two-targets-stops-only-its-delivery` | `4df2823` | ported | `EventsSqs/RemoveOneOfTwoTargetsStopsOnlyItsDelivery.cs` |
| `events__sqs.remove-targets-oversized-id-rejected-and-target-keeps-delivering` | `5861b92` | ported | `EventsSqs/RemoveTargetsOversizedIdRejectedAndTargetKeepsDelivering.cs` |
| `events__sqs.replay-redelivers-each-archived-event-exactly-once-and-never-the-out-of-window-one` | `4df2823` | ported | `EventsSqs/ReplayRedeliversEachArchivedEventExactlyOnceAndNeverTheOutOfWindowOne.cs` |
| `events__sqs.source-ip-deny-on-the-caller-address-rejects-a-direct-send-yet-admits-the-rule-target-delivery` | `f50b34c` | ported | `EventsSqs/SourceIpDenyOnTheCallerAddressRejectsADirectSendYetAdmitsTheRuleTargetDelivery.cs` |
| `events__sqs.sqs-target-message-group-id-over-100-characters-rejected` | `5861b92` | ported | `EventsSqs/SqsTargetMessageGroupIdOver100CharactersRejected.cs` |
| `events__sqs.standard-and-fifo-queue-targets-receive-the-same-json-envelope` | `5861b92` | ported | `EventsSqs/StandardAndFifoQueueTargetsReceiveTheSameJsonEnvelope.cs` |
| `events__sqs.suffix-pattern-delivers-only-values-ending-in-it` | `5861b92` | ported | `EventsSqs/SuffixPatternDeliversOnlyValuesEndingInIt.cs` |
| `events__sqs.target-input-path-over-256-characters-rejected-while-at-limit-path-delivers` | `5861b92` | ported | `EventsSqs/TargetInputPathOver256CharactersRejectedWhileAtLimitPathDelivers.cs` |
| `events__sqs.target-static-input-over-8192-characters-rejected-while-at-limit-input-delivers` | `5861b92` | ported | `EventsSqs/TargetStaticInputOver8192CharactersRejectedWhileAtLimitInputDelivers.cs` |
| `events__sqs.throttled-lambda-target-is-one-successful-attempt-with-no-retry-and-no-dlq` | `4df2823` | not ported | Lambda targets |
| `events__sqs.wildcard-pattern-withholds-keys-outside-the-glob` | `5861b92` | ported | `EventsSqs/WildcardPatternWithholdsKeysOutsideTheGlob.cs` |

## behavioral/sns

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `sns.add-permission-invalid-action-rejected` | `4df2823` | ported | `Sns/AddPermissionInvalidActionRejected.cs` |
| `sns.add-permission-lifecycle-and-duplicate-label` | `4df2823` | ported | `Sns/AddPermissionLifecycleAndDuplicateLabel.cs` |
| `sns.add-permission-malformed-account-id-rejected` | `4df2823` | ported | `Sns/AddPermissionMalformedAccountIdRejected.cs` |
| `sns.add-permission-merges-into-custom-policy` | `4df2823` | ported | `Sns/AddPermissionMergesIntoCustomPolicy.cs` |
| `sns.add-permission-nonexistent-topic-fails` | `4df2823` | ported | `Sns/AddPermissionNonexistentTopicFails.cs` |
| `sns.anything-but-equals-ignore-case-filter-withholds-every-casing-of-the-listed-values` | `8105249` | ported | `Sns/AnythingButEqualsIgnoreCaseFilterWithholdsEveryCasingOfTheListedValues.cs` |
| `sns.anything-but-list-mixing-numbers-and-strings-or-empty-rejected` | `f50b34c` | ported | `Sns/AnythingButListMixingNumbersAndStringsOrEmptyRejected.cs` |
| `sns.anything-but-wildcard-filter-withholds-matching-values-and-messages-without-the-attribute` | `f50b34c` | ported | `Sns/AnythingButWildcardFilterWithholdsMatchingValuesAndMessagesWithoutTheAttribute.cs` |
| `sns.archive-policy-on-a-standard-topic-rejected` | `f50b34c` | ported | `Sns/ArchivePolicyOnAStandardTopicRejected.cs` |
| `sns.archive-policy-with-a-key-beside-message-retention-period-rejected` | `8105249` | ported | `Sns/ArchivePolicyWithAKeyBesideMessageRetentionPeriodRejected.cs` |
| `sns.attribute-filter-json-literals-against-string-and-number-attributes` | `8105249` | ported | `Sns/AttributeFilterJsonLiteralsAgainstStringAndNumberAttributes.cs` |
| `sns.attribute-filter-matches-a-quoted-value-only-when-the-publisher-escapes-the-quote` | `8105249` | ported | `Sns/AttributeFilterMatchesAQuotedValueOnlyWhenThePublisherEscapesTheQuote.cs` |
| `sns.attribute-filter-policy-with-six-keys-rejected-while-five-keys-keep-filtering` | `8105249` | ported | `Sns/AttributeFilterPolicyWithSixKeysRejectedWhileFiveKeysKeepFiltering.cs` |
| `sns.authenticate-on-unsubscribe-refuses-the-anonymous-unsubscribe-url` | `4df2823` | not ported | HTTP/S or Lambda endpoints, which these checks build from Lambda functions and IAM roles |
| `sns.authorization-error-explicit-deny-returns-correct-code` | `4df2823` | ported | `Sns/AuthorizationErrorExplicitDenyReturnsCorrectCode.cs` |
| `sns.beginning-archive-time-marks-the-moment-archiving-was-enabled` | `f50b34c` | ported | `Sns/BeginningArchiveTimeMarksTheMomentArchivingWasEnabled.cs` |
| `sns.check-phone-number-opted-out-invalid-fails` | `4df2823` | ported | `Sns/CheckPhoneNumberOptedOutInvalidFails.cs` |
| `sns.clearing-a-filter-policy-with-an-empty-value-restores-unfiltered-delivery` | `4df2823` | ported | `Sns/ClearingAFilterPolicyWithAnEmptyValueRestoresUnfilteredDelivery.cs` |
| `sns.concurrent-add-permission-distinct-labels-all-retained` | `4df2823` | ported | `Sns/ConcurrentAddPermissionDistinctLabelsAllRetained.cs` |
| `sns.concurrent-create-topic-same-name-converges` | `4df2823` | ported | `Sns/ConcurrentCreateTopicSameNameConverges.cs` |
| `sns.concurrent-tag-resource-distinct-keys-all-retained` | `4df2823` | ported | `Sns/ConcurrentTagResourceDistinctKeysAllRetained.cs` |
| `sns.confirm-subscription-token-confirms-only-its-own-subscription-whatever-the-topic-arn` | `4df2823` | not ported | HTTP/S or Lambda endpoints, which these checks build from Lambda functions and IAM roles |
| `sns.confirm-subscription-token-is-reusable-until-unsubscribe-then-not-found` | `4df2823` | not ported | HTTP/S or Lambda endpoints, which these checks build from Lambda functions and IAM roles |
| `sns.confirmed-sqs-subscription-attributes-and-listing-agree-field-for-field` | `4df2823` | ported | `Sns/ConfirmedSqsSubscriptionAttributesAndListingAgreeFieldForField.cs` |
| `sns.content-based-deduplication-on-a-standard-topic-rejected` | `8105249` | ported | `Sns/ContentBasedDeduplicationOnAStandardTopicRejected.cs` |
| `sns.create-platform-application-unknown-platform-fails` | `4df2823` | ported | `Sns/CreatePlatformApplicationUnknownPlatformFails.cs` |
| `sns.create-platform-endpoint-nonexistent-app-fails` | `4df2823` | ported | `Sns/CreatePlatformEndpointNonexistentAppFails.cs` |
| `sns.create-platform-endpoint-same-token-with-other-custom-user-data-rejected` | `8105249` | ported | `Sns/CreatePlatformEndpointSameTokenWithOtherCustomUserDataRejected.cs` |
| `sns.create-sms-sandbox-invalid-number-rejected` | `4df2823` | ported | `Sns/CreateSmsSandboxInvalidNumberRejected.cs` |
| `sns.create-sms-sandbox-unsupported-country-code-rejected` | `4df2823` | ported | `Sns/CreateSmsSandboxUnsupportedCountryCodeRejected.cs` |
| `sns.create-topic-attributes-read-back-as-given` | `5861b92` | ported | `Sns/CreateTopicAttributesReadBackAsGiven.cs` |
| `sns.create-topic-content-based-deduplication-value-other-than-true-or-false-rejected` | `8105249` | ported | `Sns/CreateTopicContentBasedDeduplicationValueOtherThanTrueOrFalseRejected.cs` |
| `sns.create-topic-idempotent-and-conflict` | `4df2823` | ported | `Sns/CreateTopicIdempotentAndConflict.cs` |
| `sns.create-topic-invalid-attribute-creates-nothing` | `4df2823` | ported | `Sns/CreateTopicInvalidAttributeCreatesNothing.cs` |
| `sns.create-topic-maximum-message-size-outside-range-rejected` | `5861b92` | ported | `Sns/CreateTopicMaximumMessageSizeOutsideRangeRejected.cs` |
| `sns.create-topic-omitting-content-based-deduplication-returns-the-existing-fifo-topic-unchanged` | `8105249` | ported | `Sns/CreateTopicOmittingContentBasedDeduplicationReturnsTheExistingFifoTopicUnchanged.cs` |
| `sns.create-topic-with-a-delivery-policy-over-3600-seconds-of-retries-rejected-and-creates-nothing` | `8105249` | ported | `Sns/CreateTopicWithADeliveryPolicyOver3600SecondsOfRetriesRejectedAndCreatesNothing.cs` |
| `sns.create-topic-with-a-policy-over-30-kib-rejected-and-creates-nothing` | `f50b34c` | ported | `Sns/CreateTopicWithAPolicyOver30KibRejectedAndCreatesNothing.cs` |
| `sns.create-topic-with-an-unheld-attribute-is-refused-and-leaves-the-topic-unchanged` | `5861b92` | ported | `Sns/CreateTopicWithAnUnheldAttributeIsRefusedAndLeavesTheTopicUnchanged.cs` |
| `sns.create-topic-with-different-tags-rejected` | `4df2823` | ported | `Sns/CreateTopicWithDifferentTagsRejected.cs` |
| `sns.cross-region-lambda-subscription-invokes-the-function-in-its-own-region` | `4df2823` | not ported | HTTP/S or Lambda endpoints, which these checks build from Lambda functions and IAM roles |
| `sns.cross-region-sqs-subscription-delivers-with-the-topic-region-envelope` | `4df2823` | ported | `Sns/CrossRegionSqsSubscriptionDeliversWithTheTopicRegionEnvelope.cs` |
| `sns.custom-attribute-type-labels-and-string-array-survive-both-delivery-modes` | `4df2823` | ported | `Sns/CustomAttributeTypeLabelsAndStringArraySurviveBothDeliveryModes.cs` |
| `sns.delete-endpoint-malformed-arn-rejected` | `8105249` | ported | `Sns/DeleteEndpointMalformedArnRejected.cs` |
| `sns.delete-endpoint-nonexistent-idempotent` | `4df2823` | ported | `Sns/DeleteEndpointNonexistentIdempotent.cs` |
| `sns.delete-platform-application-forecloses-new-endpoints` | `abd0811` | ported | `Sns/DeletePlatformApplicationForeclosesNewEndpoints.cs` |
| `sns.delete-platform-application-nonexistent-idempotent` | `4df2823` | ported | `Sns/DeletePlatformApplicationNonexistentIdempotent.cs` |
| `sns.delete-topic-cascades-subscriptions` | `4df2823` | ported | `Sns/DeleteTopicCascadesSubscriptions.cs` |
| `sns.delete-topic-malformed-arn-rejected-while-a-never-created-topic-arn-is-accepted` | `f50b34c` | ported | `Sns/DeleteTopicMalformedArnRejectedWhileANeverCreatedTopicArnIsAccepted.cs` |
| `sns.delete-topic-then-recreate-starts-fresh` | `4df2823` | ported | `Sns/DeleteTopicThenRecreateStartsFresh.cs` |
| `sns.deleted-endpoint-queue-dead-letters-each-subscription-in-its-own-format` | `4df2823` | ported | `Sns/DeletedEndpointQueueDeadLettersEachSubscriptionInItsOwnFormat.cs` |
| `sns.deploy-cfn-fifo-topic-delivers-in-order-and-deduplicates-by-content` | `4df2823` | not ported | CloudFormation stacks |
| `sns.deploy-cfn-kms-encrypted-topic-and-queue-deliver-plaintext` | `4df2823` | not ported | CloudFormation stacks |
| `sns.deploy-cfn-removing-a-topic-inline-policy-restores-the-default-policy` | `4df2823` | not ported | CloudFormation stacks |
| `sns.deploy-cfn-stack-update-changes-a-filter-policy-in-place` | `4df2823` | not ported | CloudFormation stacks |
| `sns.deploy-cfn-subscription-filter-policy-behaves` | `4df2823` | not ported | CloudFormation stacks |
| `sns.deploy-cfn-subscription-redrive-policy-dead-letters-an-undeliverable-message` | `4df2823` | not ported | CloudFormation stacks |
| `sns.deploy-cfn-topic-policy-authorizes-only-the-named-role-and-follows-updates` | `4df2823` | not ported | CloudFormation stacks |
| `sns.deploy-cfn-topic-publish-subscribe-flow` | `4df2823` | not ported | CloudFormation stacks |
| `sns.display-name-over-100-characters-rejected` | `4df2823` | ported | `Sns/DisplayNameOver100CharactersRejected.cs` |
| `sns.e2e-topic-fanout-filter-teardown-flow` | `4df2823` | ported | `Sns/E2eTopicFanoutFilterTeardownFlow.cs` |
| `sns.email-subscription-confirmation-state-attributes` | `4df2823` | ported | `Sns/EmailSubscriptionConfirmationStateAttributes.cs` |
| `sns.email-subscription-with-raw-message-delivery-rejected` | `8105249` | ported | `Sns/EmailSubscriptionWithRawMessageDeliveryRejected.cs` |
| `sns.empty-vs-absent-message-attribute-rejected` | `4df2823` | ported | `Sns/EmptyVsAbsentMessageAttributeRejected.cs` |
| `sns.encrypted-topic-whose-key-policy-withholds-usage-refuses-publish` | `abd0811` | not ported | KMS keys |
| `sns.endpoint-custom-user-data-over-the-size-limit-rejected` | `8105249` | ported | `Sns/EndpointCustomUserDataOverTheSizeLimitRejected.cs` |
| `sns.endpoint-deleted-event-reaches-the-application-event-topic` | `8105249` | ported | `Sns/EndpointDeletedEventReachesTheApplicationEventTopic.cs` |
| `sns.endpoint-updated-event-names-the-changed-endpoint-only` | `8105249` | ported | `Sns/EndpointUpdatedEventNamesTheChangedEndpointOnly.cs` |
| `sns.explicit-maximum-message-size-262144-bounds-publish-like-the-unset-default-rejected` | `f50b34c` | ported | `Sns/ExplicitMaximumMessageSize262144BoundsPublishLikeTheUnsetDefaultRejected.cs` |
| `sns.feedback-role-without-logs-permission-still-delivers-and-writes-no-log-record` | `4df2823` | not ported | CloudWatch Logs delivery-status logging (IAM, Logs) |
| `sns.fifo-archive-replay-redelivers-archived-messages-to-a-new-subscription` | `4df2823` | ported | `Sns/FifoArchiveReplayRedeliversArchivedMessagesToANewSubscription.cs` |
| `sns.fifo-concurrent-duplicate-publish-dedup` | `4df2823` | ported | `Sns/FifoConcurrentDuplicatePublishDedup.cs` |
| `sns.fifo-concurrent-publishers-across-many-groups-keep-each-group-in-order` | `4df2823` | ported | `Sns/FifoConcurrentPublishersAcrossManyGroupsKeepEachGroupInOrder.cs` |
| `sns.fifo-content-based-dedup-hashes-only-the-body-and-an-explicit-id-overrides-it` | `f50b34c` | ported | `Sns/FifoContentBasedDedupHashesOnlyTheBodyAndAnExplicitIdOverridesIt.cs` |
| `sns.fifo-content-based-dedup-id-is-the-sha256-of-the-body` | `f50b34c` | ported | `Sns/FifoContentBasedDedupIdIsTheSha256OfTheBody.cs` |
| `sns.fifo-content-based-dedup-ignores-message-attributes` | `f50b34c` | ported | `Sns/FifoContentBasedDedupIgnoresMessageAttributes.cs` |
| `sns.fifo-content-based-deduplication-toggle-gates-publishes-without-a-deduplication-id` | `8105249` | ported | `Sns/FifoContentBasedDeduplicationToggleGatesPublishesWithoutADeduplicationId.cs` |
| `sns.fifo-content-hash-ignores-message-attributes` | `f50b34c` | ported | `Sns/FifoContentHashIgnoresMessageAttributes.cs` |
| `sns.fifo-dedup-id-equal-to-the-body-sha256-collides-with-a-content-deduplicated-publish` | `f50b34c` | ported | `Sns/FifoDedupIdEqualToTheBodySha256CollidesWithAContentDeduplicatedPublish.cs` |
| `sns.fifo-dedup-id-with-a-space-rejected` | `f50b34c` | ported | `Sns/FifoDedupIdWithASpaceRejected.cs` |
| `sns.fifo-dedup-id-with-a-space-rejected-while-every-punctuation-mark-is-accepted` | `f50b34c` | ported | `Sns/FifoDedupIdWithASpaceRejectedWhileEveryPunctuationMarkIsAccepted.cs` |
| `sns.fifo-deduplication-collapses-duplicate-publish` | `4df2823` | ported | `Sns/FifoDeduplicationCollapsesDuplicatePublish.cs` |
| `sns.fifo-delivery-preserves-order-per-group-and-carries-the-group-id` | `4df2823` | ported | `Sns/FifoDeliveryPreservesOrderPerGroupAndCarriesTheGroupId.cs` |
| `sns.fifo-explicit-dedup-id-overrides-content-based-deduplication` | `f50b34c` | ported | `Sns/FifoExplicitDedupIdOverridesContentBasedDeduplication.cs` |
| `sns.fifo-explicit-dedup-id-overrides-the-content-hash` | `f50b34c` | ported | `Sns/FifoExplicitDedupIdOverridesTheContentHash.cs` |
| `sns.fifo-message-group-and-deduplication-ids-over-128-characters-rejected` | `4df2823` | ported | `Sns/FifoMessageGroupAndDeduplicationIdsOver128CharactersRejected.cs` |
| `sns.fifo-message-group-dedup-scope-holds-per-group-under-concurrent-publishers` | `4df2823` | ported | `Sns/FifoMessageGroupDedupScopeHoldsPerGroupUnderConcurrentPublishers.cs` |
| `sns.fifo-message-group-id-validation` | `4df2823` | ported | `Sns/FifoMessageGroupIdValidation.cs` |
| `sns.fifo-publish-batch-of-eleven-entries-refused-without-consuming-their-deduplication-ids` | `f50b34c` | ported | `Sns/FifoPublishBatchOfElevenEntriesRefusedWithoutConsumingTheirDeduplicationIds.cs` |
| `sns.fifo-publish-one-byte-over-256-kib-refused-without-consuming-its-deduplication-id` | `f50b34c` | ported | `Sns/FifoPublishOneByteOver256KibRefusedWithoutConsumingItsDeduplicationId.cs` |
| `sns.fifo-publish-without-a-message-group-id-rejected-a-grouped-publish-delivers` | `4df2823` | ported | `Sns/FifoPublishWithoutAMessageGroupIdRejectedAGroupedPublishDelivers.cs` |
| `sns.fifo-sequence-numbers-monotonic-within-group` | `4df2823` | ported | `Sns/FifoSequenceNumbersMonotonicWithinGroup.cs` |
| `sns.fifo-subscription-redrive-requires-a-fifo-dlq-and-dead-letters-into-it` | `4df2823` | ported | `Sns/FifoSubscriptionRedriveRequiresAFifoDlqAndDeadLettersIntoIt.cs` |
| `sns.fifo-throughput-scope-message-group-narrows-the-deduplication-scope` | `4df2823` | ported | `Sns/FifoThroughputScopeMessageGroupNarrowsTheDeduplicationScope.cs` |
| `sns.fifo-throughput-scope-on-a-standard-topic-or-an-unknown-value-rejected` | `4df2823` | ported | `Sns/FifoThroughputScopeOnAStandardTopicOrAnUnknownValueRejected.cs` |
| `sns.fifo-topic-accepts-both-queue-types` | `4df2823` | ported | `Sns/FifoTopicAcceptsBothQueueTypes.cs` |
| `sns.fifo-topic-attributes-roundtrip` | `4df2823` | ported | `Sns/FifoTopicAttributesRoundtrip.cs` |
| `sns.fifo-topic-fans-filtered-messages-to-fifo-queues-in-group-order-and-the-deleted-topic-refuses-publish` | `4df2823` | ported | `Sns/FifoTopicFansFilteredMessagesToFifoQueuesInGroupOrderAndTheDeletedTopicRefusesPublish.cs` |
| `sns.fifo-topic-name-suffix-required` | `4df2823` | ported | `Sns/FifoTopicNameSuffixRequired.cs` |
| `sns.fifo-topic-ordering-delivery` | `4df2823` | ported | `Sns/FifoTopicOrderingDelivery.cs` |
| `sns.fifo-topic-preserves-publish-order-and-deduplicates-by-id` | `4df2823` | ported | `Sns/FifoTopicPreservesPublishOrderAndDeduplicatesById.cs` |
| `sns.fifo-topic-rejects-email-protocol` | `4df2823` | ported | `Sns/FifoTopicRejectsEmailProtocol.cs` |
| `sns.filter-policy-attribute-name-is-case-sensitive-and-withholds-a-differently-cased-key` | `8105249` | ported | `Sns/FilterPolicyAttributeNameIsCaseSensitiveAndWithholdsADifferentlyCasedKey.cs` |
| `sns.filter-policy-cidr-matches-ip-address-attributes` | `4df2823` | ported | `Sns/FilterPolicyCidrMatchesIpAddressAttributes.cs` |
| `sns.filter-policy-exists-false-and-anything-but-decide-delivery` | `4df2823` | ported | `Sns/FilterPolicyExistsFalseAndAnythingButDecideDelivery.cs` |
| `sns.filter-policy-message-body-scope-cidr-and-or-conjunction-decide-delivery` | `4df2823` | ported | `Sns/FilterPolicyMessageBodyScopeCidrAndOrConjunctionDecideDelivery.cs` |
| `sns.filter-policy-message-body-scope-counts-nested-leaf-keys-toward-the-key-limit` | `4df2823` | ported | `Sns/FilterPolicyMessageBodyScopeCountsNestedLeafKeysTowardTheKeyLimit.cs` |
| `sns.filter-policy-message-body-scope-matches-array-members-and-withholds-non-json` | `4df2823` | ported | `Sns/FilterPolicyMessageBodyScopeMatchesArrayMembersAndWithholdsNonJson.cs` |
| `sns.filter-policy-message-body-scope-numeric-exists-and-anything-but-decide-delivery` | `4df2823` | ported | `Sns/FilterPolicyMessageBodyScopeNumericExistsAndAnythingButDecideDelivery.cs` |
| `sns.filter-policy-numeric-operator-boundary-decides-delivery` | `4df2823` | ported | `Sns/FilterPolicyNumericOperatorBoundaryDecidesDelivery.cs` |
| `sns.filter-policy-numeric-operator-ignores-a-string-typed-attribute` | `4df2823` | ported | `Sns/FilterPolicyNumericOperatorIgnoresAStringTypedAttribute.cs` |
| `sns.filter-policy-one-byte-over-256-kib-rejected-and-the-stored-policy-kept` | `8105249` | ported | `Sns/FilterPolicyOneByteOver256KibRejectedAndTheStoredPolicyKept.cs` |
| `sns.filter-policy-operator-vocabulary-round-trip` | `4df2823` | ported | `Sns/FilterPolicyOperatorVocabularyRoundTrip.cs` |
| `sns.filter-policy-or-and-cross-key-conjunction-decide-delivery` | `4df2823` | ported | `Sns/FilterPolicyOrAndCrossKeyConjunctionDecideDelivery.cs` |
| `sns.filter-policy-over-150-value-combinations-rejected` | `4df2823` | ported | `Sns/FilterPolicyOver150ValueCombinationsRejected.cs` |
| `sns.filter-policy-scope-constrains-policy-shape` | `4df2823` | ported | `Sns/FilterPolicyScopeConstrainsPolicyShape.cs` |
| `sns.filter-policy-scope-set-without-a-policy-is-hidden-until-a-policy-is-set` | `4df2823` | ported | `Sns/FilterPolicyScopeSetWithoutAPolicyIsHiddenUntilAPolicyIsSet.cs` |
| `sns.filter-policy-scope-switch-away-from-message-body-rejected-while-policy-is-nested` | `4df2823` | ported | `Sns/FilterPolicyScopeSwitchAwayFromMessageBodyRejectedWhilePolicyIsNested.cs` |
| `sns.filter-policy-scope-switch-on-a-live-subscription-reroutes-delivery` | `4df2823` | ported | `Sns/FilterPolicyScopeSwitchOnALiveSubscriptionReroutesDelivery.cs` |
| `sns.filter-policy-scopes-delivery-and-lifting-it-restores-delivery` | `4df2823` | ported | `Sns/FilterPolicyScopesDeliveryAndLiftingItRestoresDelivery.cs` |
| `sns.filter-policy-string-operators-decide-delivery` | `4df2823` | ported | `Sns/FilterPolicyStringOperatorsDecideDelivery.cs` |
| `sns.filter-policy-unknown-operator-rejected` | `4df2823` | ported | `Sns/FilterPolicyUnknownOperatorRejected.cs` |
| `sns.filter-policy-wildcard-complexity-over-one-hundred-points-rejected` | `f50b34c` | ported | `Sns/FilterPolicyWildcardComplexityOverOneHundredPointsRejected.cs` |
| `sns.filter-policy-wildcard-pattern-with-four-wildcards-rejected` | `f50b34c` | ported | `Sns/FilterPolicyWildcardPatternWithFourWildcardsRejected.cs` |
| `sns.filtered-out-message-is-not-dead-lettered-for-a-deleted-endpoint` | `4df2823` | ported | `Sns/FilteredOutMessageIsNotDeadLetteredForADeletedEndpoint.cs` |
| `sns.firehose-raw-subscription-writes-the-bare-message-bodies` | `4df2823` | not ported | Firehose subscriptions (Firehose, S3, IAM) |
| `sns.firehose-subscribe-without-a-subscription-role-rejected` | `4df2823` | not ported | Firehose subscriptions (Firehose, S3, IAM) |
| `sns.firehose-subscription-role-without-put-record-dead-letters-until-granted` | `4df2823` | not ported | Firehose subscriptions (Firehose, S3, IAM) |
| `sns.firehose-subscription-writes-each-notification-envelope-into-the-stream-bucket` | `4df2823` | not ported | Firehose subscriptions (Firehose, S3, IAM) |
| `sns.get-endpoint-attributes-not-found` | `4df2823` | ported | `Sns/GetEndpointAttributesNotFound.cs` |
| `sns.get-sms-attributes-unknown-name-rejected` | `4df2823` | ported | `Sns/GetSmsAttributesUnknownNameRejected.cs` |
| `sns.get-subscription-attributes-malformed-id-rejected` | `abd0811` | ported | `Sns/GetSubscriptionAttributesMalformedIdRejected.cs` |
| `sns.get-topic-attributes-malformed-arn-rejected` | `4df2823` | ported | `Sns/GetTopicAttributesMalformedArnRejected.cs` |
| `sns.https-endpoint-failing-with-500-is-retried-then-dead-lettered` | `4df2823` | not ported | HTTP/S or Lambda endpoints, which these checks build from Lambda functions and IAM roles |
| `sns.https-raw-message-delivery-posts-the-bare-body-with-the-rawdelivery-header` | `4df2823` | not ported | HTTP/S or Lambda endpoints, which these checks build from Lambda functions and IAM roles |
| `sns.https-subscription-receives-nothing-until-confirmed-then-gets-the-notification` | `4df2823` | not ported | HTTP/S or Lambda endpoints, which these checks build from Lambda functions and IAM roles |
| `sns.https-subscription-with-a-zero-retry-delivery-policy-attempts-a-failing-notification-exactly-once` | `4df2823` | not ported | HTTP/S or Lambda endpoints, which these checks build from Lambda functions and IAM roles |
| `sns.lambda-feedback-roles-log-the-invocation-delivery-record-and-the-uninvokable-function-failure` | `4df2823` | not ported | HTTP/S or Lambda endpoints, which these checks build from Lambda functions and IAM roles |
| `sns.lambda-function-error-is-retried-by-lambda-and-never-dead-lettered-by-sns` | `4df2823` | not ported | HTTP/S or Lambda endpoints, which these checks build from Lambda functions and IAM roles |
| `sns.lambda-subscription-invocation-carries-the-sns-records-envelope` | `4df2823` | not ported | HTTP/S or Lambda endpoints, which these checks build from Lambda functions and IAM roles |
| `sns.lambda-subscription-the-function-refuses-to-sns-dead-letters-into-the-subscription-dlq` | `4df2823` | not ported | HTTP/S or Lambda endpoints, which these checks build from Lambda functions and IAM roles |
| `sns.list-endpoints-by-nonexistent-application-fails` | `4df2823` | ported | `Sns/ListEndpointsByNonexistentApplicationFails.cs` |
| `sns.list-endpoints-by-platform-application-tracks-create-and-delete` | `abd0811` | ported | `Sns/ListEndpointsByPlatformApplicationTracksCreateAndDelete.cs` |
| `sns.list-platform-applications-invalid-next-token-rejected` | `4df2823` | ported | `Sns/ListPlatformApplicationsInvalidNextTokenRejected.cs` |
| `sns.list-sms-sandbox-phone-numbers-max-results-over-limit-rejected` | `4df2823` | ported | `Sns/ListSmsSandboxPhoneNumbersMaxResultsOverLimitRejected.cs` |
| `sns.list-subscriptions-by-topic-invalid-next-token-rejected` | `abd0811` | ported | `Sns/ListSubscriptionsByTopicInvalidNextTokenRejected.cs` |
| `sns.list-subscriptions-by-topic-malformed-arn-rejected` | `abd0811` | ported | `Sns/ListSubscriptionsByTopicMalformedArnRejected.cs` |
| `sns.list-subscriptions-by-topic-pagination-exactness` | `4df2823` | ported | `Sns/ListSubscriptionsByTopicPaginationExactness.cs` |
| `sns.list-subscriptions-by-topic-reflects-state` | `4df2823` | ported | `Sns/ListSubscriptionsByTopicReflectsState.cs` |
| `sns.list-subscriptions-pages-every-subscription-exactly-once` | `4df2823` | ported | `Sns/ListSubscriptionsPagesEverySubscriptionExactlyOnce.cs` |
| `sns.list-subscriptions-paginates-and-drops-unsubscribed` | `4df2823` | ported | `Sns/ListSubscriptionsPaginatesAndDropsUnsubscribed.cs` |
| `sns.list-tags-for-nonexistent-topic-fails` | `4df2823` | ported | `Sns/ListTagsForNonexistentTopicFails.cs` |
| `sns.list-topics-and-subscriptions-forged-next-token-rejected` | `4df2823` | ported | `Sns/ListTopicsAndSubscriptionsForgedNextTokenRejected.cs` |
| `sns.list-topics-paginates-every-created-topic-exactly-once` | `4df2823` | ported | `Sns/ListTopicsPaginatesEveryCreatedTopicExactlyOnce.cs` |
| `sns.list-topics-without-list-topics-permission-rejected` | `f50b34c` | ported | `Sns/ListTopicsWithoutListTopicsPermissionRejected.cs` |
| `sns.message-attribute-name-length-and-period-rules-rejected` | `4df2823` | ported | `Sns/MessageAttributeNameLengthAndPeriodRulesRejected.cs` |
| `sns.message-attribute-value-in-the-wrong-field-for-its-data-type-rejected` | `4df2823` | ported | `Sns/MessageAttributeValueInTheWrongFieldForItsDataTypeRejected.cs` |
| `sns.message-attributes-survive-delivery-byte-for-byte` | `4df2823` | ported | `Sns/MessageAttributesSurviveDeliveryByteForByte.cs` |
| `sns.message-body-filter-literals-match-only-their-own-json-type` | `8105249` | ported | `Sns/MessageBodyFilterLiteralsMatchOnlyTheirOwnJsonType.cs` |
| `sns.message-body-filter-matches-a-property-only-by-its-json-type` | `8105249` | ported | `Sns/MessageBodyFilterMatchesAPropertyOnlyByItsJsonType.cs` |
| `sns.message-body-filter-nesting-level-multiplies-combinations-past-150-rejected` | `f50b34c` | ported | `Sns/MessageBodyFilterNestingLevelMultipliesCombinationsPast150Rejected.cs` |
| `sns.message-structure-is-honoured-only-as-lowercase-json` | `8105249` | ported | `Sns/MessageStructureIsHonouredOnlyAsLowercaseJson.cs` |
| `sns.message-structure-json-repeated-key-delivers-its-last-value` | `8105249` | ported | `Sns/MessageStructureJsonRepeatedKeyDeliversItsLastValue.cs` |
| `sns.message-structure-json-selects-the-protocol-body-and-falls-back-to-default` | `4df2823` | ported | `Sns/MessageStructureJsonSelectsTheProtocolBodyAndFallsBackToDefault.cs` |
| `sns.message-structure-json-stringifies-scalar-branches-and-ignores-object-branches` | `4df2823` | ported | `Sns/MessageStructureJsonStringifiesScalarBranchesAndIgnoresObjectBranches.cs` |
| `sns.notification-signature-verifies-against-the-signing-certificate` | `4df2823` | ported | `Sns/NotificationSignatureVerifiesAgainstTheSigningCertificate.cs` |
| `sns.number-attribute-beyond-the-precision-or-scale-bounds-rejected` | `4df2823` | ported | `Sns/NumberAttributeBeyondThePrecisionOrScaleBoundsRejected.cs` |
| `sns.number-attribute-that-does-not-parse-as-a-number-rejected` | `8105249` | ported | `Sns/NumberAttributeThatDoesNotParseAsANumberRejected.cs` |
| `sns.numeric-anything-but-on-a-number-attribute-withholds-only-the-listed-values` | `f50b34c` | ported | `Sns/NumericAnythingButOnANumberAttributeWithholdsOnlyTheListedValues.cs` |
| `sns.numeric-filter-matches-a-number-element-of-a-string-array-attribute` | `f50b34c` | ported | `Sns/NumericFilterMatchesANumberElementOfAStringArrayAttribute.cs` |
| `sns.numeric-range-filter-with-inverted-or-repeated-bounds-rejected` | `f50b34c` | ported | `Sns/NumericRangeFilterWithInvertedOrRepeatedBoundsRejected.cs` |
| `sns.op-confirm-subscription-invalid-token-rejected` | `4df2823` | ported | `Sns/OpConfirmSubscriptionInvalidTokenRejected.cs` |
| `sns.op-create-topic-invalid-name-rejected` | `4df2823` | ported | `Sns/OpCreateTopicInvalidNameRejected.cs` |
| `sns.op-set-subscription-attributes-filter-policy-roundtrip` | `4df2823` | ported | `Sns/OpSetSubscriptionAttributesFilterPolicyRoundtrip.cs` |
| `sns.op-set-subscription-attributes-invalid-name-rejected` | `4df2823` | ported | `Sns/OpSetSubscriptionAttributesInvalidNameRejected.cs` |
| `sns.op-topic-attribute-defaults-and-effective-delivery-policy` | `4df2823` | ported | `Sns/OpTopicAttributeDefaultsAndEffectiveDeliveryPolicy.cs` |
| `sns.opt-in-phone-number-invalid-rejected` | `4df2823` | ported | `Sns/OptInPhoneNumberInvalidRejected.cs` |
| `sns.overlapping-filters-fan-one-message-to-every-matching-queue-and-the-deleted-topic-refuses-publish-and-listing` | `4df2823` | ported | `Sns/OverlappingFiltersFanOneMessageToEveryMatchingQueueAndTheDeletedTopicRefusesPublishAndListing.cs` |
| `sns.pending-subscription-arn-placeholder-not-resolvable` | `4df2823` | ported | `Sns/PendingSubscriptionArnPlaceholderNotResolvable.cs` |
| `sns.phone-number-opt-out-state` | `4df2823` | ported | `Sns/PhoneNumberOptOutState.cs` |
| `sns.platform-application-bogus-credential-rejected` | `4df2823` | known gap: Other | `Sns/PlatformApplicationBogusCredentialRejected.cs` |
| `sns.platform-application-custom-attribute-round-trip` | `4df2823` | ported | `Sns/PlatformApplicationCustomAttributeRoundTrip.cs` |
| `sns.platform-application-not-found` | `4df2823` | ported | `Sns/PlatformApplicationNotFound.cs` |
| `sns.publish-batch-aggregate-size-at-the-exact-262144-byte-boundary` | `4df2823` | ported | `Sns/PublishBatchAggregateSizeAtTheExact262144ByteBoundary.cs` |
| `sns.publish-batch-content-based-dedup-collapses-duplicate-bodies-in-one-call` | `4df2823` | ported | `Sns/PublishBatchContentBasedDedupCollapsesDuplicateBodiesInOneCall.cs` |
| `sns.publish-batch-dedup-id-on-a-standard-topic-fails-only-its-entry-while-publish-refuses-the-call` | `5861b92` | ported | `Sns/PublishBatchDedupIdOnAStandardTopicFailsOnlyItsEntryWhilePublishRefusesTheCall.cs` |
| `sns.publish-batch-duplicate-ids-rejected` | `4df2823` | ported | `Sns/PublishBatchDuplicateIdsRejected.cs` |
| `sns.publish-batch-empty-fails` | `4df2823` | ported | `Sns/PublishBatchEmptyFails.cs` |
| `sns.publish-batch-empty-message-entries-fail-per-entry-even-when-no-entry-succeeds` | `5861b92` | ported | `Sns/PublishBatchEmptyMessageEntriesFailPerEntryEvenWhenNoEntrySucceeds.cs` |
| `sns.publish-batch-entry-group-or-dedup-id-over-128-characters-rejects-the-whole-batch` | `4df2823` | ported | `Sns/PublishBatchEntryGroupOrDedupIdOver128CharactersRejectsTheWholeBatch.cs` |
| `sns.publish-batch-entry-id-over-80-characters-or-with-invalid-characters-rejected` | `4df2823` | ported | `Sns/PublishBatchEntryIdOver80CharactersOrWithInvalidCharactersRejected.cs` |
| `sns.publish-batch-entry-subject-over-100-characters-fails-alone-and-its-sibling-is-delivered` | `5861b92` | ported | `Sns/PublishBatchEntrySubjectOver100CharactersFailsAloneAndItsSiblingIsDelivered.cs` |
| `sns.publish-batch-fifo-orders-entries-and-dedups-across-batches` | `4df2823` | ported | `Sns/PublishBatchFifoOrdersEntriesAndDedupsAcrossBatches.cs` |
| `sns.publish-batch-filter-policy-is-evaluated-per-entry` | `4df2823` | ported | `Sns/PublishBatchFilterPolicyIsEvaluatedPerEntry.cs` |
| `sns.publish-batch-json-structure-entry-without-default-key-fails-alone-while-a-keyed-sibling-delivers-its-sqs-value` | `5861b92` | ported | `Sns/PublishBatchJsonStructureEntryWithoutDefaultKeyFailsAloneWhileAKeyedSiblingDeliversItsSqsValue.cs` |
| `sns.publish-batch-malformed-group-id-on-a-standard-topic-fails-only-its-entry` | `5861b92` | ported | `Sns/PublishBatchMalformedGroupIdOnAStandardTopicFailsOnlyItsEntry.cs` |
| `sns.publish-batch-one-call-two-message-groups-each-keeps-its-own-order` | `4df2823` | ported | `Sns/PublishBatchOneCallTwoMessageGroupsEachKeepsItsOwnOrder.cs` |
| `sns.publish-batch-one-invalid-fifo-entry-rejected-and-no-sibling-delivered` | `4df2823` | ported | `Sns/PublishBatchOneInvalidFifoEntryRejectedAndNoSiblingDelivered.cs` |
| `sns.publish-batch-refused-entries-follow-their-ids-and-are-never-delivered` | `5861b92` | ported | `Sns/PublishBatchRefusedEntriesFollowTheirIdsAndAreNeverDelivered.cs` |
| `sns.publish-batch-success-delivery` | `4df2823` | ported | `Sns/PublishBatchSuccessDelivery.cs` |
| `sns.publish-batch-to-a-deleted-topic-not-found` | `4df2823` | ported | `Sns/PublishBatchToADeletedTopicNotFound.cs` |
| `sns.publish-batch-too-long-in-aggregate-rejected-and-nothing-delivered` | `4df2823` | ported | `Sns/PublishBatchTooLongInAggregateRejectedAndNothingDelivered.cs` |
| `sns.publish-batch-too-many-entries-rejected` | `4df2823` | ported | `Sns/PublishBatchTooManyEntriesRejected.cs` |
| `sns.publish-batch-validation-is-request-level` | `4df2823` | ported | `Sns/PublishBatchValidationIsRequestLevel.cs` |
| `sns.publish-binary-message-attribute-byte-preserved` | `4df2823` | ported | `Sns/PublishBinaryMessageAttributeBytePreserved.cs` |
| `sns.publish-by-a-target-arn-that-is-not-an-arn-rejected` | `8105249` | ported | `Sns/PublishByATargetArnThatIsNotAnArnRejected.cs` |
| `sns.publish-by-target-arn-naming-a-queue-rejected-and-the-queue-receives-nothing` | `8105249` | ported | `Sns/PublishByTargetArnNamingAQueueRejectedAndTheQueueReceivesNothing.cs` |
| `sns.publish-by-target-arn-naming-a-topic-delivers-like-topic-arn` | `4df2823` | ported | `Sns/PublishByTargetArnNamingATopicDeliversLikeTopicArn.cs` |
| `sns.publish-delivers-json-envelope-to-sqs` | `4df2823` | ported | `Sns/PublishDeliversJsonEnvelopeToSqs.cs` |
| `sns.publish-empty-message-fails` | `4df2823` | ported | `Sns/PublishEmptyMessageFails.cs` |
| `sns.publish-message-size-limit-enforced` | `4df2823` | ported | `Sns/PublishMessageSizeLimitEnforced.cs` |
| `sns.publish-message-structure-json-semantics` | `4df2823` | ported | `Sns/PublishMessageStructureJsonSemantics.cs` |
| `sns.publish-naming-a-subscription-arn-rejected-and-never-delivered` | `8105249` | ported | `Sns/PublishNamingASubscriptionArnRejectedAndNeverDelivered.cs` |
| `sns.publish-non-bmp-message-attribute-value-rejected` | `4df2823` | ported | `Sns/PublishNonBmpMessageAttributeValueRejected.cs` |
| `sns.publish-of-exactly-256-kib-delivered-intact-and-one-byte-more-rejected` | `4df2823` | ported | `Sns/PublishOfExactly256KibDeliveredIntactAndOneByteMoreRejected.cs` |
| `sns.publish-size-counts-attribute-name-type-and-value-but-not-the-subject` | `4df2823` | ported | `Sns/PublishSizeCountsAttributeNameTypeAndValueButNotTheSubject.cs` |
| `sns.publish-size-limit-counts-message-attributes` | `4df2823` | ported | `Sns/PublishSizeLimitCountsMessageAttributes.cs` |
| `sns.publish-still-delivers-to-siblings-when-a-subscribed-queue-is-deleted` | `4df2823` | ported | `Sns/PublishStillDeliversToSiblingsWhenASubscribedQueueIsDeleted.cs` |
| `sns.publish-to-a-phone-number-outside-e164-rejected` | `8105249` | ported | `Sns/PublishToAPhoneNumberOutsideE164Rejected.cs` |
| `sns.publish-to-a-topic-and-a-phone-number-refused-and-never-delivered` | `f50b34c` | ported | `Sns/PublishToATopicAndAPhoneNumberRefusedAndNeverDelivered.cs` |
| `sns.publish-to-deleted-topic-not-found` | `4df2823` | ported | `Sns/PublishToDeletedTopicNotFound.cs` |
| `sns.publish-to-topic-whose-key-is-pending-deletion-fails-kms-invalid-state` | `abd0811` | not ported | KMS keys |
| `sns.publish-unicode-body-preserved` | `4df2823` | ported | `Sns/PublishUnicodeBodyPreserved.cs` |
| `sns.publish-with-a-reserved-attribute-name-prefix-rejected` | `4df2823` | ported | `Sns/PublishWithAReservedAttributeNamePrefixRejected.cs` |
| `sns.publish-without-target-fails` | `4df2823` | ported | `Sns/PublishWithoutTargetFails.cs` |
| `sns.queue-policy-source-account-condition-decides-delivery` | `4df2823` | ported | `Sns/QueuePolicySourceAccountConditionDecidesDelivery.cs` |
| `sns.queue-policy-source-arn-of-another-topic-withholds-delivery` | `4df2823` | ported | `Sns/QueuePolicySourceArnOfAnotherTopicWithholdsDelivery.cs` |
| `sns.raw-delivery-normalises-number-attributes-the-envelope-carries-verbatim` | `4df2823` | ported | `Sns/RawDeliveryNormalisesNumberAttributesTheEnvelopeCarriesVerbatim.cs` |
| `sns.raw-delivery-to-sqs-drops-a-message-with-more-than-ten-attributes` | `4df2823` | ported | `Sns/RawDeliveryToSqsDropsAMessageWithMoreThanTenAttributes.cs` |
| `sns.raw-delivery-toggle-on-a-live-subscription-switches-the-delivered-format` | `4df2823` | ported | `Sns/RawDeliveryToggleOnALiveSubscriptionSwitchesTheDeliveredFormat.cs` |
| `sns.raw-message-delivery-drops-message-attributes-for-an-https-subscriber-but-keeps-them-for-sqs` | `4df2823` | not ported | HTTP/S or Lambda endpoints, which these checks build from Lambda functions and IAM roles |
| `sns.raw-message-delivery-flag-is-case-insensitive-and-reads-back-lowercase` | `4df2823` | ported | `Sns/RawMessageDeliveryFlagIsCaseInsensitiveAndReadsBackLowercase.cs` |
| `sns.raw-message-delivery-strips-the-envelope-for-only-that-subscription` | `4df2823` | ported | `Sns/RawMessageDeliveryStripsTheEnvelopeForOnlyThatSubscription.cs` |
| `sns.recreated-queue-with-the-same-name-resumes-delivery-on-the-old-subscription` | `4df2823` | ported | `Sns/RecreatedQueueWithTheSameNameResumesDeliveryOnTheOldSubscription.cs` |
| `sns.recreating-a-fifo-topic-with-another-content-based-deduplication-rejected` | `8105249` | ported | `Sns/RecreatingAFifoTopicWithAnotherContentBasedDeduplicationRejected.cs` |
| `sns.remove-permission-nonexistent-topic-fails` | `abd0811` | ported | `Sns/RemovePermissionNonexistentTopicFails.cs` |
| `sns.remove-permission-unknown-label-is-idempotent` | `4df2823` | ported | `Sns/RemovePermissionUnknownLabelIsIdempotent.cs` |
| `sns.repeat-create-of-an-existing-fifo-topic-without-the-fifo-attribute-rejected` | `8105249` | ported | `Sns/RepeatCreateOfAnExistingFifoTopicWithoutTheFifoAttributeRejected.cs` |
| `sns.repeat-create-topic-with-fifo-topic-false-returns-the-standard-topic` | `8105249` | ported | `Sns/RepeatCreateTopicWithFifoTopicFalseReturnsTheStandardTopic.cs` |
| `sns.replay-delivers-only-archived-messages-the-subscription-filter-policy-admits` | `8105249` | ported | `Sns/ReplayDeliversOnlyArchivedMessagesTheSubscriptionFilterPolicyAdmits.cs` |
| `sns.replay-ending-point-withholds-messages-archived-after-it` | `8105249` | ported | `Sns/ReplayEndingPointWithholdsMessagesArchivedAfterIt.cs` |
| `sns.replay-policy-on-a-topic-without-an-archive-policy-rejected` | `4df2823` | ported | `Sns/ReplayPolicyOnATopicWithoutAnArchivePolicyRejected.cs` |
| `sns.resubscribe-after-unsubscribe-mints-a-new-arn` | `4df2823` | ported | `Sns/ResubscribeAfterUnsubscribeMintsANewArn.cs` |
| `sns.same-topic-name-in-two-regions-is-two-independent-topics` | `4df2823` | ported | `Sns/SameTopicNameInTwoRegionsIsTwoIndependentTopics.cs` |
| `sns.set-endpoint-attributes-not-found` | `4df2823` | ported | `Sns/SetEndpointAttributesNotFound.cs` |
| `sns.set-platform-application-attributes-unknown-key-rejected` | `4df2823` | ported | `Sns/SetPlatformApplicationAttributesUnknownKeyRejected.cs` |
| `sns.set-sms-attributes-invalid-name-rejected` | `4df2823` | ported | `Sns/SetSmsAttributesInvalidNameRejected.cs` |
| `sns.set-sms-attributes-invalid-sms-type-rejected` | `4df2823` | ported | `Sns/SetSmsAttributesInvalidSmsTypeRejected.cs` |
| `sns.set-subscription-attributes-nonexistent-fails` | `4df2823` | ported | `Sns/SetSubscriptionAttributesNonexistentFails.cs` |
| `sns.set-topic-attribute-invalid-policy-rejected` | `4df2823` | ported | `Sns/SetTopicAttributeInvalidPolicyRejected.cs` |
| `sns.set-topic-attributes-cross-account-feedback-role-rejected` | `4df2823` | ported | `Sns/SetTopicAttributesCrossAccountFeedbackRoleRejected.cs` |
| `sns.set-topic-attributes-invalid-signature-version-rejected` | `4df2823` | ported | `Sns/SetTopicAttributesInvalidSignatureVersionRejected.cs` |
| `sns.set-topic-attributes-invalid-tracing-config-rejected` | `4df2823` | ported | `Sns/SetTopicAttributesInvalidTracingConfigRejected.cs` |
| `sns.set-topic-attributes-malformed-feedback-role-arn-rejected` | `4df2823` | ported | `Sns/SetTopicAttributesMalformedFeedbackRoleArnRejected.cs` |
| `sns.set-topic-attributes-unknown-name-fails` | `4df2823` | ported | `Sns/SetTopicAttributesUnknownNameFails.cs` |
| `sns.signature-version-two-switches-the-delivered-digest-to-sha256` | `4df2823` | ported | `Sns/SignatureVersionTwoSwitchesTheDeliveredDigestToSha256.cs` |
| `sns.sms-account-state-reads` | `4df2823` | ported | `Sns/SmsAccountStateReads.cs` |
| `sns.sms-attributes-custom-value-round-trip` | `4df2823` | ported | `Sns/SmsAttributesCustomValueRoundTrip.cs` |
| `sns.sms-attributes-filter-exactness-and-clear-via-empty` | `4df2823` | ported | `Sns/SmsAttributesFilterExactnessAndClearViaEmpty.cs` |
| `sns.sms-sandbox-delete-unknown-number` | `4df2823` | ported | `Sns/SmsSandboxDeleteUnknownNumber.cs` |
| `sns.sqs-failure-feedback-role-logs-the-denied-delivery-while-the-message-never-reaches-the-queue` | `4df2823` | not ported | CloudWatch Logs delivery-status logging (IAM, Logs) |
| `sns.sqs-subscription-delivers-the-published-message-unconditionally` | `4df2823` | ported | `Sns/SqsSubscriptionDeliversThePublishedMessageUnconditionally.cs` |
| `sns.sqs-success-feedback-role-writes-the-delivery-record-to-cloudwatch-logs` | `4df2823` | not ported | CloudWatch Logs delivery-status logging (IAM, Logs) |
| `sns.standard-topic-message-group-id-reaches-the-queue-as-its-message-group-id` | `4df2823` | ported | `Sns/StandardTopicMessageGroupIdReachesTheQueueAsItsMessageGroupId.cs` |
| `sns.standard-topic-rejects-fifo-dedup-id` | `4df2823` | ported | `Sns/StandardTopicRejectsFifoDedupId.cs` |
| `sns.string-array-attribute-that-is-not-a-json-array-matches-no-filter-policy` | `8105249` | ported | `Sns/StringArrayAttributeThatIsNotAJsonArrayMatchesNoFilterPolicy.cs` |
| `sns.string-array-message-attribute-matches-a-member-and-binary-is-ignored` | `4df2823` | ported | `Sns/StringArrayMessageAttributeMatchesAMemberAndBinaryIsIgnored.cs` |
| `sns.string-array-value-outside-its-grammar-is-delivered-verbatim-but-never-filter-matched` | `8105249` | ported | `Sns/StringArrayValueOutsideItsGrammarIsDeliveredVerbatimButNeverFilterMatched.cs` |
| `sns.subject-over-100-characters-rejected-and-the-limit-counts-characters` | `4df2823` | ported | `Sns/SubjectOver100CharactersRejectedAndTheLimitCountsCharacters.cs` |
| `sns.subject-with-a-line-break-or-control-character-rejected` | `4df2823` | ported | `Sns/SubjectWithALineBreakOrControlCharacterRejected.cs` |
| `sns.subscribe-email-pending-confirmation` | `4df2823` | ported | `Sns/SubscribeEmailPendingConfirmation.cs` |
| `sns.subscribe-email-with-a-malformed-address-rejected-and-creates-nothing` | `8105249` | ported | `Sns/SubscribeEmailWithAMalformedAddressRejectedAndCreatesNothing.cs` |
| `sns.subscribe-fifo-queue-to-standard-topic-rejected` | `4df2823` | ported | `Sns/SubscribeFifoQueueToStandardTopicRejected.cs` |
| `sns.subscribe-invalid-endpoint-rejected` | `4df2823` | ported | `Sns/SubscribeInvalidEndpointRejected.cs` |
| `sns.subscribe-invalid-filter-policy-fails` | `4df2823` | ported | `Sns/SubscribeInvalidFilterPolicyFails.cs` |
| `sns.subscribe-raw-message-delivery-end-to-end` | `4df2823` | ported | `Sns/SubscribeRawMessageDeliveryEndToEnd.cs` |
| `sns.subscribe-same-endpoint-is-idempotent` | `4df2823` | ported | `Sns/SubscribeSameEndpointIsIdempotent.cs` |
| `sns.subscribe-sms-to-a-number-outside-e164-rejected-and-creates-nothing` | `8105249` | ported | `Sns/SubscribeSmsToANumberOutsideE164RejectedAndCreatesNothing.cs` |
| `sns.subscribe-sqs-auto-confirms` | `4df2823` | ported | `Sns/SubscribeSqsAutoConfirms.cs` |
| `sns.subscribe-to-nonexistent-topic-fails` | `4df2823` | ported | `Sns/SubscribeToNonexistentTopicFails.cs` |
| `sns.subscribe-unknown-protocol-rejected` | `4df2823` | ported | `Sns/SubscribeUnknownProtocolRejected.cs` |
| `sns.subscribe-with-a-filter-policy-over-256-kib-rejected-and-creates-no-subscription` | `8105249` | ported | `Sns/SubscribeWithAFilterPolicyOver256KibRejectedAndCreatesNoSubscription.cs` |
| `sns.subscribe-with-an-unknown-attribute-rejected-and-creates-nothing` | `4df2823` | ported | `Sns/SubscribeWithAnUnknownAttributeRejectedAndCreatesNothing.cs` |
| `sns.subscription-calls-given-the-topic-arn-rejected-and-the-subscription-keeps-its-format` | `8105249` | ported | `Sns/SubscriptionCallsGivenTheTopicArnRejectedAndTheSubscriptionKeepsItsFormat.cs` |
| `sns.subscription-created-with-attributes-roundtrip` | `4df2823` | ported | `Sns/SubscriptionCreatedWithAttributesRoundtrip.cs` |
| `sns.subscription-delivery-policy-backoff-function-outside-the-four-models-rejected` | `f50b34c` | ported | `Sns/SubscriptionDeliveryPolicyBackoffFunctionOutsideTheFourModelsRejected.cs` |
| `sns.subscription-delivery-policy-reads-back-normalized-on-an-sqs-subscription` | `4df2823` | ported | `Sns/SubscriptionDeliveryPolicyReadsBackNormalizedOnAnSqsSubscription.cs` |
| `sns.subscription-filter-policy-delivery` | `4df2823` | ported | `Sns/SubscriptionFilterPolicyDelivery.cs` |
| `sns.subscription-filter-policy-update-and-validation` | `4df2823` | ported | `Sns/SubscriptionFilterPolicyUpdateAndValidation.cs` |
| `sns.subscription-raw-message-delivery-attribute` | `4df2823` | ported | `Sns/SubscriptionRawMessageDeliveryAttribute.cs` |
| `sns.subscription-redrive-policy-non-sqs-target-rejected` | `4df2823` | ported | `Sns/SubscriptionRedrivePolicyNonSqsTargetRejected.cs` |
| `sns.subscription-redrive-policy-round-trip-and-replace` | `4df2823` | ported | `Sns/SubscriptionRedrivePolicyRoundTripAndReplace.cs` |
| `sns.success-feedback-sample-rate-zero-writes-no-log-while-full-rate-logs-every-delivery` | `4df2823` | not ported | CloudWatch Logs delivery-status logging (IAM, Logs) |
| `sns.suffix-equals-ignore-case-filter-admits-any-casing-of-the-ending-only` | `8105249` | ported | `Sns/SuffixEqualsIgnoreCaseFilterAdmitsAnyCasingOfTheEndingOnly.cs` |
| `sns.tag-key-over-128-characters-rejected` | `4df2823` | ported | `Sns/TagKeyOver128CharactersRejected.cs` |
| `sns.tag-resource-lifecycle` | `4df2823` | ported | `Sns/TagResourceLifecycle.cs` |
| `sns.tag-resource-lifecycle-and-limit` | `4df2823` | ported | `Sns/TagResourceLifecycleAndLimit.cs` |
| `sns.tag-resource-nonexistent-topic-fails` | `4df2823` | ported | `Sns/TagResourceNonexistentTopicFails.cs` |
| `sns.tag-resource-on-a-subscription-arn-rejected-while-its-topic-takes-the-same-tag` | `f50b34c` | ported | `Sns/TagResourceOnASubscriptionArnRejectedWhileItsTopicTakesTheSameTag.cs` |
| `sns.tag-resource-reserved-aws-prefix-rejected` | `4df2823` | ported | `Sns/TagResourceReservedAwsPrefixRejected.cs` |
| `sns.topic-arn-of-another-region-rejected-by-a-regional-endpoint` | `4df2823` | ported | `Sns/TopicArnOfAnotherRegionRejectedByARegionalEndpoint.cs` |
| `sns.topic-attributes-subscription-counters-track-state` | `4df2823` | ported | `Sns/TopicAttributesSubscriptionCountersTrackState.cs` |
| `sns.topic-create-idempotent-by-name` | `4df2823` | ported | `Sns/TopicCreateIdempotentByName.cs` |
| `sns.topic-delete-lifecycle-and-idempotent-delete` | `4df2823` | ported | `Sns/TopicDeleteLifecycleAndIdempotentDelete.cs` |
| `sns.topic-delivery-policy-computes-effective-policy` | `4df2823` | ported | `Sns/TopicDeliveryPolicyComputesEffectivePolicy.cs` |
| `sns.topic-delivery-policy-header-content-type-outside-the-topic-level-pair-rejected` | `8105249` | ported | `Sns/TopicDeliveryPolicyHeaderContentTypeOutsideTheTopicLevelPairRejected.cs` |
| `sns.topic-delivery-policy-max-delay-over-3600-seconds-rejected` | `8105249` | ported | `Sns/TopicDeliveryPolicyMaxDelayOver3600SecondsRejected.cs` |
| `sns.topic-delivery-policy-min-delay-above-max-delay-rejected` | `8105249` | ported | `Sns/TopicDeliveryPolicyMinDelayAboveMaxDelayRejected.cs` |
| `sns.topic-delivery-policy-phase-retries-beyond-num-retries-rejected` | `8105249` | ported | `Sns/TopicDeliveryPolicyPhaseRetriesBeyondNumRetriesRejected.cs` |
| `sns.topic-delivery-policy-retry-time-over-3600-seconds-rejected-while-3600-is-stored` | `8105249` | ported | `Sns/TopicDeliveryPolicyRetryTimeOver3600SecondsRejectedWhile3600IsStored.cs` |
| `sns.topic-feedback-role-arn-and-sample-rate-round-trip` | `4df2823` | ported | `Sns/TopicFeedbackRoleArnAndSampleRateRoundTrip.cs` |
| `sns.topic-feedback-sample-rate-out-of-range-rejected` | `4df2823` | ported | `Sns/TopicFeedbackSampleRateOutOfRangeRejected.cs` |
| `sns.topic-maximum-message-size-above-256kib-requires-eligible-subscriptions` | `4df2823` | ported | `Sns/TopicMaximumMessageSizeAbove256kibRequiresEligibleSubscriptions.cs` |
| `sns.topic-maximum-message-size-round-trip-and-bounds-rejected` | `4df2823` | ported | `Sns/TopicMaximumMessageSizeRoundTripAndBoundsRejected.cs` |
| `sns.topic-mutable-attributes-round-trip-and-clear` | `4df2823` | ported | `Sns/TopicMutableAttributesRoundTripAndClear.cs` |
| `sns.topic-name-ending-in-fifo-without-the-fifo-topic-attribute-rejected` | `4df2823` | ported | `Sns/TopicNameEndingInFifoWithoutTheFifoTopicAttributeRejected.cs` |
| `sns.topic-name-length-limit-counts-the-fifo-suffix-256-accepted-257-rejected` | `f50b34c` | ported | `Sns/TopicNameLengthLimitCountsTheFifoSuffix256Accepted257Rejected.cs` |
| `sns.topic-name-with-a-period-outside-the-fifo-suffix-rejected` | `8105249` | ported | `Sns/TopicNameWithAPeriodOutsideTheFifoSuffixRejected.cs` |
| `sns.topic-names-differing-only-in-letter-case-are-distinct-topics` | `8105249` | ported | `Sns/TopicNamesDifferingOnlyInLetterCaseAreDistinctTopics.cs` |
| `sns.topic-policy-add-remove-permission` | `4df2823` | ported | `Sns/TopicPolicyAddRemovePermission.cs` |
| `sns.topic-policy-deny-on-publish-binds-the-topic-owner-until-lifted-rejected` | `f50b34c` | ported | `Sns/TopicPolicyDenyOnPublishBindsTheTopicOwnerUntilLiftedRejected.cs` |
| `sns.topic-policy-endpoint-condition-limits-which-queue-a-role-may-subscribe` | `4df2823` | ported | `Sns/TopicPolicyEndpointConditionLimitsWhichQueueARoleMaySubscribe.cs` |
| `sns.topic-policy-over-100-statements-rejected` | `5861b92` | ported | `Sns/TopicPolicyOver100StatementsRejected.cs` |
| `sns.topic-policy-over-30-kib-rejected` | `f50b34c` | ported | `Sns/TopicPolicyOver30KibRejected.cs` |
| `sns.topic-policy-principal-arn-pattern-admits-only-matching-roles` | `4df2823` | ported | `Sns/TopicPolicyPrincipalArnPatternAdmitsOnlyMatchingRoles.cs` |
| `sns.topic-policy-protocol-condition-blocks-a-real-signed-subscribe` | `4df2823` | ported | `Sns/TopicPolicyProtocolConditionBlocksARealSignedSubscribe.cs` |
| `sns.topic-policy-round-trips-and-deleted-topic-set-attributes-not-found` | `4df2823` | ported | `Sns/TopicPolicyRoundTripsAndDeletedTopicSetAttributesNotFound.cs` |
| `sns.topic-policy-statement-over-200-principals-rejected` | `f50b34c` | ported | `Sns/TopicPolicyStatementOver200PrincipalsRejected.cs` |
| `sns.topic-policy-subscribe-only-grant-refuses-the-roles-publish` | `4df2823` | ported | `Sns/TopicPolicySubscribeOnlyGrantRefusesTheRolesPublish.cs` |
| `sns.topic-set-attribute-immutable-rejected` | `4df2823` | ported | `Sns/TopicSetAttributeImmutableRejected.cs` |
| `sns.topic-subscription-counters-converge-after-concurrent-subscribes-and-unsubscribes` | `4df2823` | ported | `Sns/TopicSubscriptionCountersConvergeAfterConcurrentSubscribesAndUnsubscribes.cs` |
| `sns.topic-tags-at-create-overwrite-and-untag-absent-key` | `4df2823` | ported | `Sns/TopicTagsAtCreateOverwriteAndUntagAbsentKey.cs` |
| `sns.topic-throttle-policy-zero-receives-per-second-rejected` | `8105249` | ported | `Sns/TopicThrottlePolicyZeroReceivesPerSecondRejected.cs` |
| `sns.topic-with-an-active-archive-policy-cannot-be-deleted` | `5861b92` | ported | `Sns/TopicWithAnActiveArchivePolicyCannotBeDeleted.cs` |
| `sns.unsubscribe-malformed-arn-fails` | `4df2823` | ported | `Sns/UnsubscribeMalformedArnFails.cs` |
| `sns.unsubscribe-nonexistent-is-idempotent` | `4df2823` | ported | `Sns/UnsubscribeNonexistentIsIdempotent.cs` |
| `sns.unsubscribe-pending-subscription-rejected` | `4df2823` | ported | `Sns/UnsubscribePendingSubscriptionRejected.cs` |
| `sns.unsubscribe-removes-subscription` | `4df2823` | ported | `Sns/UnsubscribeRemovesSubscription.cs` |
| `sns.unsubscribe-stops-delivery` | `4df2823` | ported | `Sns/UnsubscribeStopsDelivery.cs` |
| `sns.unsubscribe-stops-delivery-and-attribute-lookup-is-rejected` | `4df2823` | ported | `Sns/UnsubscribeStopsDeliveryAndAttributeLookupIsRejected.cs` |
| `sns.untag-resource-nonexistent-topic-fails` | `abd0811` | ported | `Sns/UntagResourceNonexistentTopicFails.cs` |
| `sns.verify-sms-sandbox-wrong-otp-rejected` | `4df2823` | ported | `Sns/VerifySmsSandboxWrongOtpRejected.cs` |
| `sns.whitespace-only-message-is-delivered-verbatim-unlike-an-empty-message` | `8105249` | ported | `Sns/WhitespaceOnlyMessageIsDeliveredVerbatimUnlikeAnEmptyMessage.cs` |
| `sns.wildcard-complexity-over-100-points-across-fields-rejected-and-exactly-100-accepted` | `f50b34c` | ported | `Sns/WildcardComplexityOver100PointsAcrossFieldsRejectedAndExactly100Accepted.cs` |
| `sns.wildcard-filter-is-anchored-spans-empty-runs-and-its-anything-but-twin-gets-the-rest` | `f50b34c` | ported | `Sns/WildcardFilterIsAnchoredSpansEmptyRunsAndItsAnythingButTwinGetsTheRest.cs` |
| `sns.wildcard-pattern-with-four-wildcards-rejected-and-the-three-wildcard-policy-keeps-filtering` | `f50b34c` | ported | `Sns/WildcardPatternWithFourWildcardsRejectedAndTheThreeWildcardPolicyKeepsFiltering.cs` |

## behavioral/sns__sqs

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `sns__sqs.a-message-filtered-out-at-publish-time-is-never-redelivered-when-the-policy-is-relaxed` | `4df2823` | ported | `SnsSqs/AMessageFilteredOutAtPublishTimeIsNeverRedeliveredWhenThePolicyIsRelaxed.cs` |
| `sns__sqs.a-subscription-to-a-nonexistent-queue-is-accepted-and-counted` | `5861b92` | ported | `SnsSqs/ASubscriptionToANonexistentQueueIsAcceptedAndCounted.cs` |
| `sns__sqs.an-invalid-message-attribute-type-prefix-rejects-publish-and-publish-batch-alike` | `5861b92` | ported | `SnsSqs/AnInvalidMessageAttributeTypePrefixRejectsPublishAndPublishBatchAlike.cs` |
| `sns__sqs.anything-but-attribute-policy-admits-an-unlisted-array-member-but-no-string-holding-array-text` | `8105249` | ported | `SnsSqs/AnythingButAttributePolicyAdmitsAnUnlistedArrayMemberButNoStringHoldingArrayText.cs` |
| `sns__sqs.anything-but-prefix-attribute-policy-splits-publishes-with-its-prefix-complement` | `5861b92` | ported | `SnsSqs/AnythingButPrefixAttributePolicySplitsPublishesWithItsPrefixComplement.cs` |
| `sns__sqs.anything-but-suffix-attribute-filter-withholds-values-ending-in-the-suffix` | `f50b34c` | ported | `SnsSqs/AnythingButSuffixAttributeFilterWithholdsValuesEndingInTheSuffix.cs` |
| `sns__sqs.anything-but-suffix-with-a-numeric-operand-is-refused-and-the-stored-policy-keeps-filtering` | `f50b34c` | ported | `SnsSqs/AnythingButSuffixWithANumericOperandIsRefusedAndTheStoredPolicyKeepsFiltering.cs` |
| `sns__sqs.anything-but-wildcard-attribute-filter-delivers-only-hosts-outside-the-pattern` | `f50b34c` | ported | `SnsSqs/AnythingButWildcardAttributeFilterDeliversOnlyHostsOutsideThePattern.cs` |
| `sns__sqs.api-subscribe-leaves-queue-policy-unchanged` | `5861b92` | ported | `SnsSqs/ApiSubscribeLeavesQueuePolicyUnchanged.cs` |
| `sns__sqs.archive-replay-marks-each-replayed-notification` | `5861b92` | ported | `SnsSqs/ArchiveReplayMarksEachReplayedNotification.cs` |
| `sns__sqs.attribute-cidr-filter-with-prefix-length-32-is-rejected-and-31-delivers-its-pair` | `5861b92` | ported | `SnsSqs/AttributeCidrFilterWithPrefixLength32IsRejectedAnd31DeliversItsPair.cs` |
| `sns__sqs.attribute-equals-ignore-case-filter-matches-any-casing-but-not-a-longer-value` | `5861b92` | ported | `SnsSqs/AttributeEqualsIgnoreCaseFilterMatchesAnyCasingButNotALongerValue.cs` |
| `sns__sqs.attribute-prefix-filter-delivers-only-values-that-begin-with-the-prefix` | `5861b92` | ported | `SnsSqs/AttributePrefixFilterDeliversOnlyValuesThatBeginWithThePrefix.cs` |
| `sns__sqs.bare-number-in-an-attribute-policy-matches-number-attributes-by-value` | `8105249` | ported | `SnsSqs/BareNumberInAnAttributePolicyMatchesNumberAttributesByValue.cs` |
| `sns__sqs.cidr-attribute-policy-past-32-bits-is-rejected-and-a-24-block-matches-array-members` | `f50b34c` | ported | `SnsSqs/CidrAttributePolicyPast32BitsIsRejectedAndA24BlockMatchesArrayMembers.cs` |
| `sns__sqs.content-based-dedup-switched-off-on-a-fifo-topic-rejects-an-idless-publish-until-switched-back-on` | `8105249` | ported | `SnsSqs/ContentBasedDedupSwitchedOffOnAFifoTopicRejectsAnIdlessPublishUntilSwitchedBackOn.cs` |
| `sns__sqs.content-based-deduplication-on-a-standard-topic-rejected-and-its-identical-bodies-both-delivered` | `8105249` | known gap: EmulatorBudget | `SnsSqs/ContentBasedDeduplicationOnAStandardTopicRejectedAndItsIdenticalBodiesBothDelivered.cs` |
| `sns__sqs.content-deduplicating-fifo-queue-keeps-identical-bodies-its-fifo-topic-sent-under-distinct-ids` | `8105249` | known gap: EmulatorBudget | `SnsSqs/ContentDeduplicatingFifoQueueKeepsIdenticalBodiesItsFifoTopicSentUnderDistinctIds.cs` |
| `sns__sqs.dedup-id-reused-across-groups-survives-only-when-topic-and-queue-scope-it-per-group` | `5861b92` | ported | `SnsSqs/DedupIdReusedAcrossGroupsSurvivesOnlyWhenTopicAndQueueScopeItPerGroup.cs` |
| `sns__sqs.delivery-policy-on-an-sqs-subscription-rejected` | `5861b92` | ported | `SnsSqs/DeliveryPolicyOnAnSqsSubscriptionRejected.cs` |
| `sns__sqs.e2e-count-sns-topic-sqs-subscribers-lifecycle` | `5861b92` | not ported | CloudFormation stacks |
| `sns__sqs.equals-ignore-case-with-a-numeric-operand-is-refused-and-its-string-form-delivers` | `8105249` | ported | `SnsSqs/EqualsIgnoreCaseWithANumericOperandIsRefusedAndItsStringFormDelivers.cs` |
| `sns__sqs.exists-false-withholds-a-message-published-without-attributes` | `5861b92` | ported | `SnsSqs/ExistsFalseWithholdsAMessagePublishedWithoutAttributes.cs` |
| `sns__sqs.fifo-content-hash-ignores-the-subject-so-a-resubjected-body-reaches-the-queue-once` | `8105249` | ported | `SnsSqs/FifoContentHashIgnoresTheSubjectSoAResubjectedBodyReachesTheQueueOnce.cs` |
| `sns__sqs.fifo-missing-dedup-id-rejected-until-content-based-dedup-enabled` | `abd0811` | ported | `SnsSqs/FifoMissingDedupIdRejectedUntilContentBasedDedupEnabled.cs` |
| `sns__sqs.fifo-queue-arn-keeps-its-suffix-through-the-subscription-and-delivery-attributes` | `5861b92` | ported | `SnsSqs/FifoQueueArnKeepsItsSuffixThroughTheSubscriptionAndDeliveryAttributes.cs` |
| `sns__sqs.fifo-queue-subscription-to-a-standard-topic-rejected` | `5861b92` | ported | `SnsSqs/FifoQueueSubscriptionToAStandardTopicRejected.cs` |
| `sns__sqs.fifo-queue-subscription-with-a-standard-dlq-rejected` | `f50b34c` | ported | `SnsSqs/FifoQueueSubscriptionWithAStandardDlqRejected.cs` |
| `sns__sqs.fifo-topic-and-fifo-queue-conversion-to-standard-rejected` | `5861b92` | ported | `SnsSqs/FifoTopicAndFifoQueueConversionToStandardRejected.cs` |
| `sns__sqs.fifo-topic-and-fifo-queue-without-the-suffix-rejected-while-the-suffixed-pair-delivers` | `5861b92` | ported | `SnsSqs/FifoTopicAndFifoQueueWithoutTheSuffixRejectedWhileTheSuffixedPairDelivers.cs` |
| `sns__sqs.fifo-topic-attribute-true-in-upper-case-creates-a-fifo-topic-that-delivers-in-group-order` | `f50b34c` | ported | `SnsSqs/FifoTopicAttributeTrueInUpperCaseCreatesAFifoTopicThatDeliversInGroupOrder.cs` |
| `sns__sqs.fifo-topic-attribute-value-other-than-true-or-false-rejected-and-creates-nothing` | `f50b34c` | ported | `SnsSqs/FifoTopicAttributeValueOtherThanTrueOrFalseRejectedAndCreatesNothing.cs` |
| `sns__sqs.fifo-topic-counts-both-fifo-and-standard-queue-subscribers` | `5861b92` | ported | `SnsSqs/FifoTopicCountsBothFifoAndStandardQueueSubscribers.cs` |
| `sns__sqs.fifo-topic-deduplication-withholds-the-duplicate-from-a-standard-queue` | `5861b92` | ported | `SnsSqs/FifoTopicDeduplicationWithholdsTheDuplicateFromAStandardQueue.cs` |
| `sns__sqs.fifo-topic-delivers-a-group-in-publish-order-with-its-dedup-ids-and-drops-the-repeat` | `5861b92` | ported | `SnsSqs/FifoTopicDeliversAGroupInPublishOrderWithItsDedupIdsAndDropsTheRepeat.cs` |
| `sns__sqs.fifo-topic-envelope-at-the-fifo-queue-carries-the-publish-sequence-number` | `5861b92` | ported | `SnsSqs/FifoTopicEnvelopeAtTheFifoQueueCarriesThePublishSequenceNumber.cs` |
| `sns__sqs.fifo-topic-false-creates-a-standard-topic-that-delivers-ungrouped-publishes` | `8105249` | ported | `SnsSqs/FifoTopicFalseCreatesAStandardTopicThatDeliversUngroupedPublishes.cs` |
| `sns__sqs.fifo-topic-republish-with-a-used-dedup-id-is-accepted-but-never-delivered` | `5861b92` | ported | `SnsSqs/FifoTopicRepublishWithAUsedDedupIdIsAcceptedButNeverDelivered.cs` |
| `sns__sqs.fifo-topic-republish-with-reused-dedup-id-never-reaches-the-fifo-queue` | `5861b92` | ported | `SnsSqs/FifoTopicRepublishWithReusedDedupIdNeverReachesTheFifoQueue.cs` |
| `sns__sqs.fifo-topic-set-active-hands-the-fifo-queue-its-own-trace-parent` | `f50b34c` | ported | `SnsSqs/FifoTopicSetActiveHandsTheFifoQueueItsOwnTraceParent.cs` |
| `sns__sqs.fifo-topic-standard-queue-subscriber-gets-no-message-group-id` | `5861b92` | ported | `SnsSqs/FifoTopicStandardQueueSubscriberGetsNoMessageGroupId.cs` |
| `sns__sqs.fifo-topic-standard-queue-subscription-accepts-a-standard-dlq` | `f50b34c` | ported | `SnsSqs/FifoTopicStandardQueueSubscriptionAcceptsAStandardDlq.cs` |
| `sns__sqs.fifo-topic-subscription-filter-policy-withholds-non-matching-messages` | `4df2823` | ported | `SnsSqs/FifoTopicSubscriptionFilterPolicyWithholdsNonMatchingMessages.cs` |
| `sns__sqs.fifo-topic-withholds-a-deduplicated-publish-from-fifo-and-standard-queues` | `5861b92` | ported | `SnsSqs/FifoTopicWithholdsADeduplicatedPublishFromFifoAndStandardQueues.cs` |
| `sns__sqs.ipv6-cidr-attribute-policy-at-128-bits-is-refused-and-a-48-block-delivers-its-members` | `8105249` | ported | `SnsSqs/Ipv6CidrAttributePolicyAt128BitsIsRefusedAndA48BlockDeliversItsMembers.cs` |
| `sns__sqs.json-message-structure-still-carries-message-attributes-to-a-raw-queue` | `5861b92` | ported | `SnsSqs/JsonMessageStructureStillCarriesMessageAttributesToARawQueue.cs` |
| `sns__sqs.list-operations-treat-an-empty-next-token-as-the-first-page` | `f50b34c` | ported | `SnsSqs/ListOperationsTreatAnEmptyNextTokenAsTheFirstPage.cs` |
| `sns__sqs.list-subscriptions-by-topic-on-a-nonexistent-topic-rejected` | `5861b92` | ported | `SnsSqs/ListSubscriptionsByTopicOnANonexistentTopicRejected.cs` |
| `sns__sqs.list-subscriptions-by-topic-with-another-regions-topic-arn-rejected` | `5861b92` | ported | `SnsSqs/ListSubscriptionsByTopicWithAnotherRegionsTopicArnRejected.cs` |
| `sns__sqs.message-attribute-name-outside-the-allowed-charset-rejected` | `4df2823` | ported | `SnsSqs/MessageAttributeNameOutsideTheAllowedCharsetRejected.cs` |
| `sns__sqs.message-body-anything-but-filter-withholds-listed-values-and-a-missing-key` | `5861b92` | ported | `SnsSqs/MessageBodyAnythingButFilterWithholdsListedValuesAndAMissingKey.cs` |
| `sns__sqs.message-body-array-property-meets-anything-but-and-numeric-member-by-member` | `f50b34c` | ported | `SnsSqs/MessageBodyArrayPropertyMeetsAnythingButAndNumericMemberByMember.cs` |
| `sns__sqs.message-body-cidr-filter-delivers-only-addresses-inside-a-22-block` | `5861b92` | ported | `SnsSqs/MessageBodyCidrFilterDeliversOnlyAddressesInsideA22Block.cs` |
| `sns__sqs.message-body-equals-ignore-case-filter-admits-every-casing-but-no-near-miss` | `5861b92` | ported | `SnsSqs/MessageBodyEqualsIgnoreCaseFilterAdmitsEveryCasingButNoNearMiss.cs` |
| `sns__sqs.message-body-exists-true-matches-null-and-empty-values` | `5861b92` | ported | `SnsSqs/MessageBodyExistsTrueMatchesNullAndEmptyValues.cs` |
| `sns__sqs.message-body-exists-true-matches-only-a-leaf-value` | `5861b92` | ported | `SnsSqs/MessageBodyExistsTrueMatchesOnlyALeafValue.cs` |
| `sns__sqs.message-body-filter-matches-a-key-inside-an-array-of-objects` | `5861b92` | ported | `SnsSqs/MessageBodyFilterMatchesAKeyInsideAnArrayOfObjects.cs` |
| `sns__sqs.message-body-nested-or-under-an-object-delivers-either-branch-only-with-its-sibling` | `5861b92` | ported | `SnsSqs/MessageBodyNestedOrUnderAnObjectDeliversEitherBranchOnlyWithItsSibling.cs` |
| `sns__sqs.message-body-numeric-range-filter-honours-both-bounds-and-exponent-form` | `5861b92` | ported | `SnsSqs/MessageBodyNumericRangeFilterHonoursBothBoundsAndExponentForm.cs` |
| `sns__sqs.message-body-or-of-two-numeric-ranges-on-one-key-delivers-only-values-outside-the-gap` | `8105249` | ported | `SnsSqs/MessageBodyOrOfTwoNumericRangesOnOneKeyDeliversOnlyValuesOutsideTheGap.cs` |
| `sns__sqs.message-body-prefix-filter-withholds-case-variants-and-inner-matches` | `5861b92` | ported | `SnsSqs/MessageBodyPrefixFilterWithholdsCaseVariantsAndInnerMatches.cs` |
| `sns__sqs.message-body-string-array-with-no-matching-element-is-withheld` | `5861b92` | ported | `SnsSqs/MessageBodyStringArrayWithNoMatchingElementIsWithheld.cs` |
| `sns__sqs.message-body-suffix-filter-withholds-case-trailing-and-path-mismatches` | `5861b92` | ported | `SnsSqs/MessageBodySuffixFilterWithholdsCaseTrailingAndPathMismatches.cs` |
| `sns__sqs.number-attribute-is-invisible-to-a-message-body-scoped-numeric-policy` | `5861b92` | ported | `SnsSqs/NumberAttributeIsInvisibleToAMessageBodyScopedNumericPolicy.cs` |
| `sns__sqs.number-attribute-numeric-equality-matches-every-spelling-of-the-value` | `5861b92` | ported | `SnsSqs/NumberAttributeNumericEqualityMatchesEverySpellingOfTheValue.cs` |
| `sns__sqs.numeric-anything-but-on-a-number-attribute-withholds-listed-values-in-every-spelling` | `f50b34c` | ported | `SnsSqs/NumericAnythingButOnANumberAttributeWithholdsListedValuesInEverySpelling.cs` |
| `sns__sqs.numeric-attribute-bound-given-as-a-string-is-rejected-and-one-past-a-billion-filters-by-value` | `f50b34c` | ported | `SnsSqs/NumericAttributeBoundGivenAsAStringIsRejectedAndOnePastABillionFiltersByValue.cs` |
| `sns__sqs.numeric-filter-matches-a-string-array-attribute-by-any-numeric-element` | `f50b34c` | ported | `SnsSqs/NumericFilterMatchesAStringArrayAttributeByAnyNumericElement.cs` |
| `sns__sqs.numeric-range-on-a-number-attribute-splits-publishes-at-both-bounds-with-its-complement` | `5861b92` | ported | `SnsSqs/NumericRangeOnANumberAttributeSplitsPublishesAtBothBoundsWithItsComplement.cs` |
| `sns__sqs.or-branch-holding-a-nested-object-is-refused-for-attributes-and-delivers-under-body-scope` | `8105249` | ported | `SnsSqs/OrBranchHoldingANestedObjectIsRefusedForAttributesAndDeliversUnderBodyScope.cs` |
| `sns__sqs.or-branch-under-a-shared-key-delivers-only-publishes-satisfying-the-conjunct-and-one-branch` | `5861b92` | ported | `SnsSqs/OrBranchUnderASharedKeyDeliversOnlyPublishesSatisfyingTheConjunctAndOneBranch.cs` |
| `sns__sqs.or-with-a-single-branch-is-refused-and-two-branches-deliver-either` | `f50b34c` | ported | `SnsSqs/OrWithASingleBranchIsRefusedAndTwoBranchesDeliverEither.cs` |
| `sns__sqs.platform-application-event-endpoint-created-notifies-configured-topic` | `4df2823` | ported | `SnsSqs/PlatformApplicationEventEndpointCreatedNotifiesConfiguredTopic.cs` |
| `sns__sqs.prefix-filter-ignores-a-number-typed-attribute-but-matches-its-string-twin` | `8105249` | ported | `SnsSqs/PrefixFilterIgnoresANumberTypedAttributeButMatchesItsStringTwin.cs` |
| `sns__sqs.protocol-string-is-case-insensitive-and-resolves-to-the-existing-subscription` | `5861b92` | ported | `SnsSqs/ProtocolStringIsCaseInsensitiveAndResolvesToTheExistingSubscription.cs` |
| `sns__sqs.publish-batch-delivered-message-attributes-never-mix-across-entries` | `5861b92` | ported | `SnsSqs/PublishBatchDeliveredMessageAttributesNeverMixAcrossEntries.cs` |
| `sns__sqs.publish-batch-entry-reserved-attribute-name-prefix-rejects-the-whole-batch` | `5861b92` | ported | `SnsSqs/PublishBatchEntryReservedAttributeNamePrefixRejectsTheWholeBatch.cs` |
| `sns__sqs.publish-batch-fifo-entry-missing-dedup-id-rejects-the-whole-batch` | `abd0811` | ported | `SnsSqs/PublishBatchFifoEntryMissingDedupIdRejectsTheWholeBatch.cs` |
| `sns__sqs.publish-batch-total-bounded-by-a-raised-topic-maximum-message-size-rejected` | `5861b92` | ported | `SnsSqs/PublishBatchTotalBoundedByARaisedTopicMaximumMessageSizeRejected.cs` |
| `sns__sqs.publish-one-byte-over-topic-maximum-message-size-rejected` | `5861b92` | ported | `SnsSqs/PublishOneByteOverTopicMaximumMessageSizeRejected.cs` |
| `sns__sqs.publish-refused-over-a-lowered-topic-maximum-message-size-until-it-is-raised` | `5861b92` | ported | `SnsSqs/PublishRefusedOverALoweredTopicMaximumMessageSizeUntilItIsRaised.cs` |
| `sns__sqs.publisher-trace-header-reaches-the-queue-as-its-aws-trace-header` | `f50b34c` | ported | `SnsSqs/PublisherTraceHeaderReachesTheQueueAsItsAwsTraceHeader.cs` |
| `sns__sqs.queue-maximum-message-size-does-not-bound-sns-delivery` | `4df2823` | ported | `SnsSqs/QueueMaximumMessageSizeDoesNotBoundSnsDelivery.cs` |
| `sns__sqs.queue-named-fifo-without-the-fifo-queue-attribute-rejected-and-the-attributed-queue-joins-a-fifo-topic` | `5861b92` | ported | `SnsSqs/QueueNamedFifoWithoutTheFifoQueueAttributeRejectedAndTheAttributedQueueJoinsAFifoTopic.cs` |
| `sns__sqs.queue-policy-scoped-to-one-topic-dead-letters-another-topics-notification` | `f50b34c` | ported | `SnsSqs/QueuePolicyScopedToOneTopicDeadLettersAnotherTopicsNotification.cs` |
| `sns__sqs.queue-subscribed-after-a-publish-never-receives-that-earlier-notification` | `5861b92` | ported | `SnsSqs/QueueSubscribedAfterAPublishNeverReceivesThatEarlierNotification.cs` |
| `sns__sqs.queue-with-one-policy-statement-per-topic-receives-from-each-topic` | `5861b92` | ported | `SnsSqs/QueueWithOnePolicyStatementPerTopicReceivesFromEachTopic.cs` |
| `sns__sqs.raw-delivery-maps-ten-typed-publish-attributes-onto-the-sqs-message` | `5861b92` | ported | `SnsSqs/RawDeliveryMapsTenTypedPublishAttributesOntoTheSqsMessage.cs` |
| `sns__sqs.raw-message-delivery-toggled-on-one-subscription-leaves-a-sibling-subscriptions-format-untouched` | `5861b92` | ported | `SnsSqs/RawMessageDeliveryToggledOnOneSubscriptionLeavesASiblingSubscriptionsFormatUntouched.cs` |
| `sns__sqs.raw-message-delivery-with-a-non-boolean-value-rejected` | `5861b92` | ported | `SnsSqs/RawMessageDeliveryWithANonBooleanValueRejected.cs` |
| `sns__sqs.redrive-policy-naming-a-topic-as-dead-letter-target-rejected` | `f50b34c` | ported | `SnsSqs/RedrivePolicyNamingATopicAsDeadLetterTargetRejected.cs` |
| `sns__sqs.redrive-policy-without-a-dead-letter-target-rejected-and-the-prior-queue-kept` | `f50b34c` | ported | `SnsSqs/RedrivePolicyWithoutADeadLetterTargetRejectedAndThePriorQueueKept.cs` |
| `sns__sqs.refused-delivery-dead-letters-into-a-kms-encrypted-dlq-whose-key-grants-sns` | `8105249` | not ported | KMS keys |
| `sns__sqs.refused-queue-delivery-dead-letters-the-notification-its-sibling-received` | `5861b92` | known gap: SnsUngrantedQueues | `SnsSqs/RefusedQueueDeliveryDeadLettersTheNotificationItsSiblingReceived.cs` |
| `sns__sqs.repeat-create-of-a-fifo-topic-with-content-based-dedup-changed-rejected` | `8105249` | ported | `SnsSqs/RepeatCreateOfAFifoTopicWithContentBasedDedupChangedRejected.cs` |
| `sns__sqs.resubscribing-the-same-queue-is-idempotent-and-does-not-inflate-the-count` | `5861b92` | ported | `SnsSqs/ResubscribingTheSameQueueIsIdempotentAndDoesNotInflateTheCount.cs` |
| `sns__sqs.resubscribing-with-different-attributes-rejected-and-the-original-is-unchanged` | `5861b92` | ported | `SnsSqs/ResubscribingWithDifferentAttributesRejectedAndTheOriginalIsUnchanged.cs` |
| `sns__sqs.sns-filter-policy-message-body-scope-suppresses-non-matching` | `4df2823` | ported | `SnsSqs/SnsFilterPolicyMessageBodyScopeSuppressesNonMatching.cs` |
| `sns__sqs.sns-filter-policy-scope-is-orthogonal-and-message-body-matches-nested-keys` | `4df2823` | ported | `SnsSqs/SnsFilterPolicyScopeIsOrthogonalAndMessageBodyMatchesNestedKeys.cs` |
| `sns__sqs.sns-publish-batch-delivers-one-envelope-per-entry-to-the-subscribed-queue` | `4df2823` | ported | `SnsSqs/SnsPublishBatchDeliversOneEnvelopePerEntryToTheSubscribedQueue.cs` |
| `sns__sqs.sns-sqs-queue-policy-deny-suppresses-delivery` | `4df2823` | ported | `SnsSqs/SnsSqsQueuePolicyDenySuppressesDelivery.cs` |
| `sns__sqs.sns-subscription-dlq-captures-the-notification-the-endpoint-policy-denied` | `4df2823` | ported | `SnsSqs/SnsSubscriptionDlqCapturesTheNotificationTheEndpointPolicyDenied.cs` |
| `sns__sqs.sns-to-sqs-envelope-carries-the-subject-and-typed-message-attributes` | `4df2823` | ported | `SnsSqs/SnsToSqsEnvelopeCarriesTheSubjectAndTypedMessageAttributes.cs` |
| `sns__sqs.source-ip-deny-on-the-publisher-address-rejects-a-direct-send-yet-admits-sns-delivery` | `f50b34c` | ported | `SnsSqs/SourceIpDenyOnThePublisherAddressRejectsADirectSendYetAdmitsSnsDelivery.cs` |
| `sns__sqs.sqs-envelope-raw-bytes-are-pretty-printed-in-canonical-key-order` | `4df2823` | ported | `SnsSqs/SqsEnvelopeRawBytesArePrettyPrintedInCanonicalKeyOrder.cs` |
| `sns__sqs.sqs-subscriber-count-aggregates-across-topics-and-excludes-other-protocols` | `5861b92` | ported | `SnsSqs/SqsSubscriberCountAggregatesAcrossTopicsAndExcludesOtherProtocols.cs` |
| `sns__sqs.sqs-subscriber-count-is-region-scoped-a-cross-region-subscription-lists-only-in-the-topics-region` | `5861b92` | ported | `SnsSqs/SqsSubscriberCountIsRegionScopedACrossRegionSubscriptionListsOnlyInTheTopicsRegion.cs` |
| `sns__sqs.sqs-subscriber-count-via-list-subscriptions-by-topic-matches-the-account-listing` | `5861b92` | ported | `SnsSqs/SqsSubscriberCountViaListSubscriptionsByTopicMatchesTheAccountListing.cs` |
| `sns__sqs.sqs-subscriber-without-a-queue-policy-is-counted-but-delivery-blocked` | `5861b92` | known gap: SnsUngrantedQueues | `SnsSqs/SqsSubscriberWithoutAQueuePolicyIsCountedButDeliveryBlocked.cs` |
| `sns__sqs.sqs-subscription-attributes-round-trip-defaults-and-omit-undeclared-policies` | `5861b92` | ported | `SnsSqs/SqsSubscriptionAttributesRoundTripDefaultsAndOmitUndeclaredPolicies.cs` |
| `sns__sqs.standard-queue-receives-from-a-standard-and-a-fifo-topic` | `5861b92` | ported | `SnsSqs/StandardQueueReceivesFromAStandardAndAFifoTopic.cs` |
| `sns__sqs.string-array-attribute-meets-anything-but-and-exact-match-twin-policies-member-by-member` | `5861b92` | ported | `SnsSqs/StringArrayAttributeMeetsAnythingButAndExactMatchTwinPoliciesMemberByMember.cs` |
| `sns__sqs.string-array-attribute-members-meet-prefix-and-numeric-policies-one-by-one` | `f50b34c` | ported | `SnsSqs/StringArrayAttributeMembersMeetPrefixAndNumericPoliciesOneByOne.cs` |
| `sns__sqs.subscribe-queue-arn-without-name-rejected` | `5861b92` | ported | `SnsSqs/SubscribeQueueArnWithoutNameRejected.cs` |
| `sns__sqs.subscribe-to-a-nonexistent-topic-rejected` | `5861b92` | ported | `SnsSqs/SubscribeToANonexistentTopicRejected.cs` |
| `sns__sqs.subscribe-with-a-queue-url-instead-of-its-arn-rejected` | `5861b92` | ported | `SnsSqs/SubscribeWithAQueueUrlInsteadOfItsArnRejected.cs` |
| `sns__sqs.subscribe-with-an-unsupported-protocol-rejected` | `5861b92` | ported | `SnsSqs/SubscribeWithAnUnsupportedProtocolRejected.cs` |
| `sns__sqs.suffix-attribute-policy-matches-a-string-array-member-but-not-the-array-text-in-a-string` | `8105249` | ported | `SnsSqs/SuffixAttributePolicyMatchesAStringArrayMemberButNotTheArrayTextInAString.cs` |
| `sns__sqs.the-same-queue-subscribed-to-two-topics-is-counted-separately-under-each` | `5861b92` | ported | `SnsSqs/TheSameQueueSubscribedToTwoTopicsIsCountedSeparatelyUnderEach.cs` |
| `sns__sqs.topic-and-subscription-attribute-validation-messages-rejected` | `f50b34c` | ported | `SnsSqs/TopicAndSubscriptionAttributeValidationMessagesRejected.cs` |
| `sns__sqs.topic-confirmed-counter-keeps-counting-a-deleted-queues-subscription` | `5861b92` | ported | `SnsSqs/TopicConfirmedCounterKeepsCountingADeletedQueuesSubscription.cs` |
| `sns__sqs.topic-raised-to-one-mib-delivers-a-large-payload-intact` | `5861b92` | ported | `SnsSqs/TopicRaisedToOneMibDeliversALargePayloadIntact.cs` |
| `sns__sqs.unsubscribe-removes-exactly-one-subscriber-and-a-repeat-is-a-no-op` | `5861b92` | ported | `SnsSqs/UnsubscribeRemovesExactlyOneSubscriberAndARepeatIsANoOp.cs` |

## behavioral/sqs

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `sqs.account-relative-queue-path-sends-receives-and-deletes` | `763441b` | ported | `Sqs/AccountRelativeQueuePathSendsReceivesAndDeletes.cs` |
| `sqs.add-permission-account-arn-instead-of-account-id-rejected` | `763441b` | ported | `Sqs/AddPermissionAccountArnInsteadOfAccountIdRejected.cs` |
| `sqs.add-permission-invalid-action-rejected` | `4df2823` | ported | `Sqs/AddPermissionInvalidActionRejected.cs` |
| `sqs.add-permission-ip-address-as-principal-rejected` | `763441b` | ported | `Sqs/AddPermissionIpAddressAsPrincipalRejected.cs` |
| `sqs.add-permission-more-than-seven-actions-in-a-statement-rejected` | `abd0811` | ported | `Sqs/AddPermissionMoreThanSevenActionsInAStatementRejected.cs` |
| `sqs.add-permission-naming-a-batch-action-rejected` | `5861b92` | ported | `Sqs/AddPermissionNamingABatchActionRejected.cs` |
| `sqs.add-permission-naming-the-own-account-leaves-a-policyless-role-denied` | `763441b` | ported | `Sqs/AddPermissionNamingTheOwnAccountLeavesAPolicylessRoleDenied.cs` |
| `sqs.add-permission-nonexistent-queue-rejected` | `abd0811` | ported | `Sqs/AddPermissionNonexistentQueueRejected.cs` |
| `sqs.add-permission-over-limit-rejected` | `4df2823` | ported | `Sqs/AddPermissionOverLimitRejected.cs` |
| `sqs.add-permission-reusing-an-existing-label-rejected` | `abd0811` | ported | `Sqs/AddPermissionReusingAnExistingLabelRejected.cs` |
| `sqs.add-permission-statement-has-no-condition-beside-a-source-ip-policy` | `763441b` | ported | `Sqs/AddPermissionStatementHasNoConditionBesideASourceIpPolicy.cs` |
| `sqs.add-permission-stores-a-label-outside-the-documented-form-verbatim` | `763441b` | ported | `Sqs/AddPermissionStoresALabelOutsideTheDocumentedFormVerbatim.cs` |
| `sqs.add-permission-wildcard-action-normalizes-to-sqs-star` | `abd0811` | ported | `Sqs/AddPermissionWildcardActionNormalizesToSqsStar.cs` |
| `sqs.add-remove-permission` | `4df2823` | ported | `Sqs/AddRemovePermission.cs` |
| `sqs.add-remove-permission-updates-policy` | `4df2823` | ported | `Sqs/AddRemovePermissionUpdatesPolicy.cs` |
| `sqs.alias-aws-sqs-resolves-to-an-aws-managed-key-that-encrypts-transparently` | `abd0811` | not ported | KMS keys |
| `sqs.approx-count-tracks` | `4df2823` | ported | `Sqs/ApproxCountTracks.cs` |
| `sqs.approximate-counters-converge-through-receive-release-and-delete` | `4df2823` | ported | `Sqs/ApproximateCountersConvergeThroughReceiveReleaseAndDelete.cs` |
| `sqs.approximate-receive-count-increments` | `4df2823` | ported | `Sqs/ApproximateReceiveCountIncrements.cs` |
| `sqs.attribute-change-advances-last-modified-timestamp-and-keeps-created-timestamp` | `8105249` | ported | `Sqs/AttributeChangeAdvancesLastModifiedTimestampAndKeepsCreatedTimestamp.cs` |
| `sqs.attribute-name-refused-on-send-is-accepted-as-a-receive-filter` | `f50b34c` | ported | `Sqs/AttributeNameRefusedOnSendIsAcceptedAsAReceiveFilter.cs` |
| `sqs.attribute-string-value-with-a-disallowed-character-rejected` | `f50b34c` | ported | `Sqs/AttributeStringValueWithADisallowedCharacterRejected.cs` |
| `sqs.bad-receipt-handle` | `4df2823` | ported | `Sqs/BadReceiptHandle.cs` |
| `sqs.bare-queue-name-of-a-deleted-queue-rejected` | `763441b` | ported | `Sqs/BareQueueNameOfADeletedQueueRejected.cs` |
| `sqs.batch-actions-authorize-under-their-singular-action` | `4df2823` | ported | `Sqs/BatchActionsAuthorizeUnderTheirSingularAction.cs` |
| `sqs.batch-entry-id-character-and-length-rules-rejected` | `4df2823` | ported | `Sqs/BatchEntryIdCharacterAndLengthRulesRejected.cs` |
| `sqs.batch-entry-ids-differing-only-in-case-are-distinct-entries` | `8105249` | ported | `Sqs/BatchEntryIdsDifferingOnlyInCaseAreDistinctEntries.cs` |
| `sqs.batch-entry-over-queue-max-message-size-fails-alone` | `4df2823` | ported | `Sqs/BatchEntryOverQueueMaxMessageSizeFailsAlone.cs` |
| `sqs.batch-message-operations-on-a-deleted-queue-rejected` | `abd0811` | ported | `Sqs/BatchMessageOperationsOnADeletedQueueRejected.cs` |
| `sqs.batch-partial-failure-envelope-fields` | `4df2823` | ported | `Sqs/BatchPartialFailureEnvelopeFields.cs` |
| `sqs.batch-request-validation-rejected` | `4df2823` | ported | `Sqs/BatchRequestValidationRejected.cs` |
| `sqs.batch-send-partial-failure` | `4df2823` | ported | `Sqs/BatchSendPartialFailure.cs` |
| `sqs.batch-send-partial-mixed` | `4df2823` | ported | `Sqs/BatchSendPartialMixed.cs` |
| `sqs.batch-send-receive-count` | `4df2823` | ported | `Sqs/BatchSendReceiveCount.cs` |
| `sqs.batch-total-size-counts-message-attributes-not-only-bodies` | `4df2823` | ported | `Sqs/BatchTotalSizeCountsMessageAttributesNotOnlyBodies.cs` |
| `sqs.batch-total-size-exceeds-limit-rejected` | `4df2823` | ported | `Sqs/BatchTotalSizeExceedsLimitRejected.cs` |
| `sqs.binary-message-attribute` | `4df2823` | ported | `Sqs/BinaryMessageAttribute.cs` |
| `sqs.by-queue-allow-policy-narrowed-after-wiring-withholds-redrive-from-the-dropped-source` | `8105249` | ported | `Sqs/ByQueueAllowPolicyNarrowedAfterWiringWithholdsRedriveFromTheDroppedSource.cs` |
| `sqs.cancel-completed-message-move-task-rejected` | `763441b` | ported | `Sqs/CancelCompletedMessageMoveTaskRejected.cs` |
| `sqs.cancel-message-move-task-conserves-messages` | `4df2823` | ported | `Sqs/CancelMessageMoveTaskConservesMessages.cs` |
| `sqs.cancel-message-move-task-with-a-completed-tasks-handle-rejected` | `763441b` | ported | `Sqs/CancelMessageMoveTaskWithACompletedTasksHandleRejected.cs` |
| `sqs.chained-dead-letter-queues-carry-a-message-through-both-hops` | `f50b34c` | ported | `Sqs/ChainedDeadLetterQueuesCarryAMessageThroughBothHops.cs` |
| `sqs.change-message-visibility-batch` | `4df2823` | ported | `Sqs/ChangeMessageVisibilityBatch.cs` |
| `sqs.change-message-visibility-batch-deleted-message-entry-fails-alone-rejected` | `f50b34c` | ported | `Sqs/ChangeMessageVisibilityBatchDeletedMessageEntryFailsAloneRejected.cs` |
| `sqs.change-message-visibility-batch-partial` | `4df2823` | ported | `Sqs/ChangeMessageVisibilityBatchPartial.cs` |
| `sqs.change-message-visibility-batch-partial-failure` | `4df2823` | ported | `Sqs/ChangeMessageVisibilityBatchPartialFailure.cs` |
| `sqs.change-message-visibility-batch-refused-entries-keep-their-own-ids-rejected` | `5861b92` | ported | `Sqs/ChangeMessageVisibilityBatchRefusedEntriesKeepTheirOwnIdsRejected.cs` |
| `sqs.change-message-visibility-batch-refusing-every-entry-still-answers` | `5861b92` | ported | `Sqs/ChangeMessageVisibilityBatchRefusingEveryEntryStillAnswers.cs` |
| `sqs.change-message-visibility-batch-repeated-receipt-handle-last-entry-wins` | `4df2823` | ported | `Sqs/ChangeMessageVisibilityBatchRepeatedReceiptHandleLastEntryWins.cs` |
| `sqs.change-message-visibility-expired-handle-accepted` | `4df2823` | ported | `Sqs/ChangeMessageVisibilityExpiredHandleAccepted.cs` |
| `sqs.change-message-visibility-extends` | `4df2823` | ported | `Sqs/ChangeMessageVisibilityExtends.cs` |
| `sqs.change-message-visibility-extends-timeout` | `4df2823` | ported | `Sqs/ChangeMessageVisibilityExtendsTimeout.cs` |
| `sqs.change-message-visibility-invalid-receipt-handle` | `4df2823` | ported | `Sqs/ChangeMessageVisibilityInvalidReceiptHandle.cs` |
| `sqs.change-message-visibility-on-a-deleted-messages-handle-rejected` | `763441b` | ported | `Sqs/ChangeMessageVisibilityOnADeletedMessagesHandleRejected.cs` |
| `sqs.change-message-visibility-receipt-handle-with-prepended-characters-rejected` | `5861b92` | ported | `Sqs/ChangeMessageVisibilityReceiptHandleWithPrependedCharactersRejected.cs` |
| `sqs.change-message-visibility-zero-makes-immediately-visible` | `4df2823` | ported | `Sqs/ChangeMessageVisibilityZeroMakesImmediatelyVisible.cs` |
| `sqs.change-visibility-on-expired-handle-rejected` | `4df2823` | ported | `Sqs/ChangeVisibilityOnExpiredHandleRejected.cs` |
| `sqs.change-visibility-path-only-word-account-url-refused` | `5861b92` | ported | `Sqs/ChangeVisibilityPathOnlyWordAccountUrlRefused.cs` |
| `sqs.changed-visibility-timeout-counts-from-the-change-not-the-receive` | `8105249` | ported | `Sqs/ChangedVisibilityTimeoutCountsFromTheChangeNotTheReceive.cs` |
| `sqs.changed-visibility-timeout-is-not-kept-for-the-next-receive` | `8105249` | ported | `Sqs/ChangedVisibilityTimeoutIsNotKeptForTheNextReceive.cs` |
| `sqs.changevis0-reexposes` | `4df2823` | ported | `Sqs/Changevis0Reexposes.cs` |
| `sqs.clearing-kms-master-key-id-does-not-restore-sse-sqs` | `abd0811` | not ported | KMS keys |
| `sqs.cli-output-text-mode` | `4df2823` | ported | `Sqs/CliOutputTextMode.cs` |
| `sqs.cli-query-jmespath-filter` | `4df2823` | ported | `Sqs/CliQueryJmespathFilter.cs` |
| `sqs.cli-script-sqs-fanout` | `4df2823` | ported | `Sqs/CliScriptSqsFanout.cs` |
| `sqs.cli-sqs-create-send-receive-delete` | `4df2823` | ported | `Sqs/CliSqsCreateSendReceiveDelete.cs` |
| `sqs.cli-sqs-nonexistent-queue-error` | `4df2823` | ported | `Sqs/CliSqsNonexistentQueueError.cs` |
| `sqs.client-on-the-queue-url-host-sends-and-receives-on-that-queue` | `4df2823` | ported | `Sqs/ClientOnTheQueueUrlHostSendsAndReceivesOnThatQueue.cs` |
| `sqs.cloudwatch-alarm-state-transition-recorded` | `4df2823` | not ported | CloudWatch alarms |
| `sqs.conc-limits-and-fanout-fifo-stale-owner-handle-rejected-after-handoff` | `4df2823` | ported | `Sqs/ConcLimitsAndFanoutFifoStaleOwnerHandleRejectedAfterHandoff.cs` |
| `sqs.conc-limits-and-fanout-in-flight-disjoint-and-cmv-zero-redelivers-exact-subset` | `4df2823` | ported | `Sqs/ConcLimitsAndFanoutInFlightDisjointAndCmvZeroRedeliversExactSubset.cs` |
| `sqs.concurrent-create-queue-same-name-converges-to-one-queue` | `4df2823` | ported | `Sqs/ConcurrentCreateQueueSameNameConvergesToOneQueue.cs` |
| `sqs.concurrent-fifo-dedup-race` | `4df2823` | ported | `Sqs/ConcurrentFifoDedupRace.cs` |
| `sqs.concurrent-receive-no-duplicate-delivery` | `4df2823` | ported | `Sqs/ConcurrentReceiveNoDuplicateDelivery.cs` |
| `sqs.concurrent-set-queue-attributes-last-writer-wins` | `4df2823` | ported | `Sqs/ConcurrentSetQueueAttributesLastWriterWins.cs` |
| `sqs.concurrent-set-queue-attributes-on-distinct-attributes-lose-no-update` | `4df2823` | ported | `Sqs/ConcurrentSetQueueAttributesOnDistinctAttributesLoseNoUpdate.cs` |
| `sqs.concurrent-tag-queue-no-lost-updates` | `4df2823` | ported | `Sqs/ConcurrentTagQueueNoLostUpdates.cs` |
| `sqs.content-based-dedup-hash-ignores-group-id-and-trace-header` | `763441b` | ported | `Sqs/ContentBasedDedupHashIgnoresGroupIdAndTraceHeader.cs` |
| `sqs.content-based-dedup-id-is-the-sha256-of-the-body` | `4df2823` | ported | `Sqs/ContentBasedDedupIdIsTheSha256OfTheBody.cs` |
| `sqs.content-based-deduplication-toggled-on-live-fifo-queue` | `4df2823` | ported | `Sqs/ContentBasedDeduplicationToggledOnLiveFifoQueue.cs` |
| `sqs.content-based-fifo-empty-dedup-id-rejected-without-falling-back-to-the-hash` | `f50b34c` | ported | `Sqs/ContentBasedFifoEmptyDedupIdRejectedWithoutFallingBackToTheHash.cs` |
| `sqs.content-based-fifo-explicit-dedup-id-replaces-the-body-hash` | `f50b34c` | ported | `Sqs/ContentBasedFifoExplicitDedupIdReplacesTheBodyHash.cs` |
| `sqs.create-fifo-queue-after-set-queue-attributes-compares-current-values` | `4df2823` | ported | `Sqs/CreateFifoQueueAfterSetQueueAttributesComparesCurrentValues.cs` |
| `sqs.create-fifo-queue-without-suffix-fails` | `4df2823` | ported | `Sqs/CreateFifoQueueWithoutSuffixFails.cs` |
| `sqs.create-queue-after-set-queue-attributes-compares-current-values` | `4df2823` | ported | `Sqs/CreateQueueAfterSetQueueAttributesComparesCurrentValues.cs` |
| `sqs.create-queue-existing-name-different-policy-not-conflicting` | `4df2823` | ported | `Sqs/CreateQueueExistingNameDifferentPolicyNotConflicting.cs` |
| `sqs.create-queue-existing-name-different-tags-rejected` | `4df2823` | ported | `Sqs/CreateQueueExistingNameDifferentTagsRejected.cs` |
| `sqs.create-queue-invalid-attribute-creates-nothing-rejected` | `4df2823` | ported | `Sqs/CreateQueueInvalidAttributeCreatesNothingRejected.cs` |
| `sqs.create-queue-malformed-redrive-allow-policy-rejected` | `f50b34c` | ported | `Sqs/CreateQueueMalformedRedriveAllowPolicyRejected.cs` |
| `sqs.create-queue-name-conflict-different-attributes-rejected` | `4df2823` | ported | `Sqs/CreateQueueNameConflictDifferentAttributesRejected.cs` |
| `sqs.create-queue-names-differing-only-in-case-return-distinct-urls-to-isolated-queues` | `f50b34c` | ported | `Sqs/CreateQueueNamesDifferingOnlyInCaseReturnDistinctUrlsToIsolatedQueues.cs` |
| `sqs.create-queue-policy-over-fifty-principals-creates-nothing-rejected` | `5861b92` | ported | `Sqs/CreateQueuePolicyOverFiftyPrincipalsCreatesNothingRejected.cs` |
| `sqs.create-queue-policy-over-twenty-statements-creates-nothing-rejected` | `5861b92` | ported | `Sqs/CreateQueuePolicyOverTwentyStatementsCreatesNothingRejected.cs` |
| `sqs.create-queue-policy-statement-over-ten-conditions-creates-nothing-rejected` | `5861b92` | ported | `Sqs/CreateQueuePolicyStatementOverTenConditionsCreatesNothingRejected.cs` |
| `sqs.create-queue-redrive-policy-with-an-unknown-key-rejected` | `8105249` | ported | `Sqs/CreateQueueRedrivePolicyWithAnUnknownKeyRejected.cs` |
| `sqs.create-queue-unknown-or-miscased-attribute-key-rejected` | `5861b92` | ported | `Sqs/CreateQueueUnknownOrMiscasedAttributeKeyRejected.cs` |
| `sqs.create-queue-with-a-read-only-attribute-rejected` | `abd0811` | ported | `Sqs/CreateQueueWithAReadOnlyAttributeRejected.cs` |
| `sqs.create-queue-with-fifty-one-tags-creates-nothing-rejected` | `f50b34c` | ported | `Sqs/CreateQueueWithFiftyOneTagsCreatesNothingRejected.cs` |
| `sqs.custom-attribute-type-label-with-a-disallowed-character-rejected` | `f50b34c` | ported | `Sqs/CustomAttributeTypeLabelWithADisallowedCharacterRejected.cs` |
| `sqs.custom-type-label-outside-the-xml-character-set-rejected` | `f50b34c` | ported | `Sqs/CustomTypeLabelOutsideTheXmlCharacterSetRejected.cs` |
| `sqs.custom-type-message-attribute-value-errors-use-different-type-names` | `abd0811` | ported | `Sqs/CustomTypeMessageAttributeValueErrorsUseDifferentTypeNames.cs` |
| `sqs.dead-letter-queue-redrive-after-max-receive-count` | `4df2823` | ported | `Sqs/DeadLetterQueueRedriveAfterMaxReceiveCount.cs` |
| `sqs.dead-letter-source-listing-max-results-above-range-rejected` | `763441b` | ported | `Sqs/DeadLetterSourceListingMaxResultsAboveRangeRejected.cs` |
| `sqs.dead-letter-source-listing-without-max-results-carries-no-next-token` | `763441b` | ported | `Sqs/DeadLetterSourceListingWithoutMaxResultsCarriesNoNextToken.cs` |
| `sqs.dead-letter-wiring-to-another-region-rejected` | `4df2823` | ported | `Sqs/DeadLetterWiringToAnotherRegionRejected.cs` |
| `sqs.dead-lettered-message-keeps-its-identity-and-names-its-source-queue` | `4df2823` | ported | `Sqs/DeadLetteredMessageKeepsItsIdentityAndNamesItsSourceQueue.cs` |
| `sqs.dead-lettered-message-moves-on-through-a-chained-dead-letter-queue` | `f50b34c` | ported | `Sqs/DeadLetteredMessageMovesOnThroughAChainedDeadLetterQueue.cs` |
| `sqs.dead-lettered-messages-source-handle-visibility-change-rejected` | `f50b34c` | ported | `Sqs/DeadLetteredMessagesSourceHandleVisibilityChangeRejected.cs` |
| `sqs.default-max-message-size-is-one-mib-boundary` | `4df2823` | ported | `Sqs/DefaultMaxMessageSizeIsOneMibBoundary.cs` |
| `sqs.delay-queue` | `4df2823` | ported | `Sqs/DelayQueue.cs` |
| `sqs.delayed-message-sent-timestamp-is-the-send-time-and-first-receive-follows-the-timer` | `f50b34c` | ported | `Sqs/DelayedMessageSentTimestampIsTheSendTimeAndFirstReceiveFollowsTheTimer.cs` |
| `sqs.delayed-messages-are-counted-separately-from-visible-and-in-flight` | `4df2823` | ported | `Sqs/DelayedMessagesAreCountedSeparatelyFromVisibleAndInFlight.cs` |
| `sqs.delete-and-visibility-batches-duplicate-ids-rejected` | `4df2823` | ported | `Sqs/DeleteAndVisibilityBatchesDuplicateIdsRejected.cs` |
| `sqs.delete-and-visibility-batches-over-ten-entries-rejected` | `4df2823` | ported | `Sqs/DeleteAndVisibilityBatchesOverTenEntriesRejected.cs` |
| `sqs.delete-and-visibility-batches-receipt-handle-from-another-queue-fails-alone` | `4df2823` | ported | `Sqs/DeleteAndVisibilityBatchesReceiptHandleFromAnotherQueueFailsAlone.cs` |
| `sqs.delete-message-batch` | `4df2823` | ported | `Sqs/DeleteMessageBatch.cs` |
| `sqs.delete-message-batch-empty-request` | `4df2823` | ported | `Sqs/DeleteMessageBatchEmptyRequest.cs` |
| `sqs.delete-message-batch-every-entry-foreign-answers-with-all-failed-rejected` | `5861b92` | ported | `Sqs/DeleteMessageBatchEveryEntryForeignAnswersWithAllFailedRejected.cs` |
| `sqs.delete-message-batch-partial-failure` | `4df2823` | ported | `Sqs/DeleteMessageBatchPartialFailure.cs` |
| `sqs.delete-message-batch-refused-entries-keep-their-own-ids-and-messages-rejected` | `5861b92` | ported | `Sqs/DeleteMessageBatchRefusedEntriesKeepTheirOwnIdsAndMessagesRejected.cs` |
| `sqs.delete-message-batch-with-both-receipt-handles-of-one-message-removes-it` | `763441b` | ported | `Sqs/DeleteMessageBatchWithBothReceiptHandlesOfOneMessageRemovesIt.cs` |
| `sqs.delete-message-before-any-receive-by-message-id-rejected` | `763441b` | ported | `Sqs/DeleteMessageBeforeAnyReceiveByMessageIdRejected.cs` |
| `sqs.delete-message-by-its-sent-message-id-before-any-receive-rejected` | `763441b` | ported | `Sqs/DeleteMessageByItsSentMessageIdBeforeAnyReceiveRejected.cs` |
| `sqs.delete-message-invalid-receipt-handle-rejected` | `4df2823` | ported | `Sqs/DeleteMessageInvalidReceiptHandleRejected.cs` |
| `sqs.delete-message-repeated-with-the-same-receipt-handle-succeeds` | `4df2823` | ported | `Sqs/DeleteMessageRepeatedWithTheSameReceiptHandleSucceeds.cs` |
| `sqs.delete-message-stale-receipt-handle-after-redelivery-succeeds` | `4df2823` | ported | `Sqs/DeleteMessageStaleReceiptHandleAfterRedeliverySucceeds.cs` |
| `sqs.delete-message-with-a-message-id-or-cut-receipt-handle-rejected` | `f50b34c` | ported | `Sqs/DeleteMessageWithAMessageIdOrCutReceiptHandleRejected.cs` |
| `sqs.delete-queue-by-a-case-flipped-url-rejected-and-the-queue-survives` | `f50b34c` | known gap: Validation | `Sqs/DeleteQueueByACaseFlippedUrlRejectedAndTheQueueSurvives.cs` |
| `sqs.delete-then-empty` | `4df2823` | ported | `Sqs/DeleteThenEmpty.cs` |
| `sqs.deleted-queue-name-is-accepted-again-as-a-new-queue-after-its-60-second-window` | `f50b34c` | known gap: Validation | `Sqs/DeletedQueueNameIsAcceptedAgainAsANewQueueAfterIts60SecondWindow.cs` |
| `sqs.deploy-cfn-attribute-update-takes-effect` | `4df2823` | not ported | CloudFormation stacks |
| `sqs.deploy-cfn-dlq-redrive-behaves` | `4df2823` | not ported | CloudFormation stacks |
| `sqs.deploy-cfn-encryption-update-keeps-earlier-messages-readable` | `4df2823` | not ported | CloudFormation stacks |
| `sqs.deploy-cfn-fifo-dlq-redrive-allow-policy-admits-only-the-stack-source` | `4df2823` | not ported | CloudFormation stacks |
| `sqs.deploy-cfn-fifo-queue-dedup-behaves` | `4df2823` | not ported | CloudFormation stacks |
| `sqs.deploy-cfn-kms-queue-inline-policy-enforces-key-and-queue-grants` | `4df2823` | not ported | CloudFormation stacks |
| `sqs.deploy-cfn-queue-behaves` | `4df2823` | not ported | CloudFormation stacks |
| `sqs.deploy-cfn-queue-invalid-message-contents-rejected` | `4df2823` | not ported | CloudFormation stacks |
| `sqs.deploy-cfn-queue-policy-grants-role-and-update-revokes` | `4df2823` | not ported | CloudFormation stacks |
| `sqs.deploy-cfn-stack-delete-removes-queue` | `4df2823` | not ported | CloudFormation stacks |
| `sqs.dlq-deny-non-sqs-producers-refuses-direct-send-but-admits-redrive` | `763441b` | ported | `Sqs/DlqDenyNonSqsProducersRefusesDirectSendButAdmitsRedrive.cs` |
| `sqs.dlq-deny-producers-except-sqs-rejects-a-direct-send-and-admits-redrive` | `763441b` | ported | `Sqs/DlqDenyProducersExceptSqsRejectsADirectSendAndAdmitsRedrive.cs` |
| `sqs.dlq-move-preserves-standard-enqueue-timestamp-and-resets-it-for-fifo` | `4df2823` | ported | `Sqs/DlqMovePreservesStandardEnqueueTimestampAndResetsItForFifo.cs` |
| `sqs.dlq-move-withheld-until-the-maxreceivecount-th-delivery` | `4df2823` | ported | `Sqs/DlqMoveWithheldUntilTheMaxreceivecountThDelivery.cs` |
| `sqs.dlq-moves-only-the-undeleted-message-after-four-deliveries` | `4df2823` | ported | `Sqs/DlqMovesOnlyTheUndeletedMessageAfterFourDeliveries.cs` |
| `sqs.dlq-redrive` | `4df2823` | ported | `Sqs/DlqRedrive.cs` |
| `sqs.duplicate-batch-ids` | `4df2823` | ported | `Sqs/DuplicateBatchIds.cs` |
| `sqs.e2e-delay-queue-then-consume` | `4df2823` | ported | `Sqs/E2eDelayQueueThenConsume.cs` |
| `sqs.e2e-dlq-redrive-full-cycle` | `4df2823` | ported | `Sqs/E2eDlqRedriveFullCycle.cs` |
| `sqs.e2e-permission-boundary-then-revoke` | `4df2823` | ported | `Sqs/E2ePermissionBoundaryThenRevoke.cs` |
| `sqs.e2e-work-queue-pattern` | `4df2823` | ported | `Sqs/E2eWorkQueuePattern.cs` |
| `sqs.earlier-receipt-handle-still-releases-a-redelivered-message` | `f50b34c` | ported | `Sqs/EarlierReceiptHandleStillReleasesARedeliveredMessage.cs` |
| `sqs.empty-binary-trace-header-rejected` | `763441b` | ported | `Sqs/EmptyBinaryTraceHeaderRejected.cs` |
| `sqs.empty-collection-parameters-validated-inconsistently` | `4df2823` | known gap: Other | `Sqs/EmptyCollectionParametersValidatedInconsistently.cs` |
| `sqs.empty-message-body` | `4df2823` | ported | `Sqs/EmptyMessageBody.cs` |
| `sqs.empty-receipt-handle-rejected-and-the-message-kept` | `8105249` | ported | `Sqs/EmptyReceiptHandleRejectedAndTheMessageKept.cs` |
| `sqs.empty-vs-absent-message-attribute-preserved` | `4df2823` | ported | `Sqs/EmptyVsAbsentMessageAttributePreserved.cs` |
| `sqs.fair-queue-lone-noisy-tenant-backlog-drains-fully-while-in-flight` | `763441b` | ported | `Sqs/FairQueueLoneNoisyTenantBacklogDrainsFullyWhileInFlight.cs` |
| `sqs.fair-queue-sole-tenant-backlog-drains-past-noisy-threshold` | `763441b` | ported | `Sqs/FairQueueSoleTenantBacklogDrainsPastNoisyThreshold.cs` |
| `sqs.fifo-batch-entry-reusing-a-sent-dedup-id-is-not-enqueued` | `763441b` | ported | `Sqs/FifoBatchEntryReusingASentDedupIdIsNotEnqueued.cs` |
| `sqs.fifo-batch-entry-without-dedup-id-rejected` | `763441b` | ported | `Sqs/FifoBatchEntryWithoutDedupIdRejected.cs` |
| `sqs.fifo-batch-entry-without-deduplication-id-rejected` | `763441b` | ported | `Sqs/FifoBatchEntryWithoutDeduplicationIdRejected.cs` |
| `sqs.fifo-batch-over-ten-entries-rejected-claims-no-deduplication-ids` | `f50b34c` | ported | `Sqs/FifoBatchOverTenEntriesRejectedClaimsNoDeduplicationIds.cs` |
| `sqs.fifo-batch-retry-of-a-single-send-reports-its-original-ids` | `763441b` | ported | `Sqs/FifoBatchRetryOfASingleSendReportsItsOriginalIds.cs` |
| `sqs.fifo-batch-retry-of-an-already-sent-dedup-id-enqueues-no-duplicate` | `763441b` | ported | `Sqs/FifoBatchRetryOfAnAlreadySentDedupIdEnqueuesNoDuplicate.cs` |
| `sqs.fifo-batch-with-a-group-less-entry-rejected-whole-and-group-stream-unchanged` | `4df2823` | ported | `Sqs/FifoBatchWithAGroupLessEntryRejectedWholeAndGroupStreamUnchanged.cs` |
| `sqs.fifo-batch-with-a-non-ascii-group-id-entry-rejected-whole` | `8105249` | ported | `Sqs/FifoBatchWithANonAsciiGroupIdEntryRejectedWhole.cs` |
| `sqs.fifo-concurrent-senders-preserve-per-sender-order` | `4df2823` | ported | `Sqs/FifoConcurrentSendersPreservePerSenderOrder.cs` |
| `sqs.fifo-content-based-dedup` | `4df2823` | ported | `Sqs/FifoContentBasedDedup.cs` |
| `sqs.fifo-content-based-dedup-ignores-attributes` | `4df2823` | ported | `Sqs/FifoContentBasedDedupIgnoresAttributes.cs` |
| `sqs.fifo-dead-letter-queue-move-sets-dedup-id-to-original-message-id` | `4df2823` | ported | `Sqs/FifoDeadLetterQueueMoveSetsDedupIdToOriginalMessageId.cs` |
| `sqs.fifo-dedup` | `4df2823` | ported | `Sqs/FifoDedup.cs` |
| `sqs.fifo-dedup-id-reusable-after-dedup-window-elapses` | `4df2823` | ported | `Sqs/FifoDedupIdReusableAfterDedupWindowElapses.cs` |
| `sqs.fifo-dedup-id-spans-single-and-batch-sends` | `763441b` | ported | `Sqs/FifoDedupIdSpansSingleAndBatchSends.cs` |
| `sqs.fifo-dedup-replay-pins-original-payload-then-fresh-id-advances` | `abd0811` | ported | `Sqs/FifoDedupReplayPinsOriginalPayloadThenFreshIdAdvances.cs` |
| `sqs.fifo-dedup-scope-message-group-allows-same-dedup-id-in-different-groups` | `4df2823` | ported | `Sqs/FifoDedupScopeMessageGroupAllowsSameDedupIdInDifferentGroups.cs` |
| `sqs.fifo-dedup-survives-consumer-delete` | `4df2823` | ported | `Sqs/FifoDedupSurvivesConsumerDelete.cs` |
| `sqs.fifo-delete-message-batch-released-handle-entry-fails-alone-rejected` | `f50b34c` | ported | `Sqs/FifoDeleteMessageBatchReleasedHandleEntryFailsAloneRejected.cs` |
| `sqs.fifo-deleted-head-visibility-change-rejected-and-group-stays-open` | `763441b` | ported | `Sqs/FifoDeletedHeadVisibilityChangeRejectedAndGroupStaysOpen.cs` |
| `sqs.fifo-dlq-redrive-returns-a-group-to-its-fifo-source-in-order-as-new-messages` | `f50b34c` | ported | `Sqs/FifoDlqRedriveReturnsAGroupToItsFifoSourceInOrderAsNewMessages.cs` |
| `sqs.fifo-duplicate-sent-while-original-in-flight-is-never-queued` | `763441b` | ported | `Sqs/FifoDuplicateSentWhileOriginalInFlightIsNeverQueued.cs` |
| `sqs.fifo-exactly-once-multiple-sends` | `4df2823` | ported | `Sqs/FifoExactlyOnceMultipleSends.cs` |
| `sqs.fifo-group-blocked-by-a-poison-message-resumes-after-the-dlq-move` | `4df2823` | ported | `Sqs/FifoGroupBlockedByAPoisonMessageResumesAfterTheDlqMove.cs` |
| `sqs.fifo-group-head-released-at-zero-visibility-precedes-its-successor` | `763441b` | ported | `Sqs/FifoGroupHeadReleasedAtZeroVisibilityPrecedesItsSuccessor.cs` |
| `sqs.fifo-group-held-for-the-extended-visibility-timeout-not-the-original` | `4df2823` | ported | `Sqs/FifoGroupHeldForTheExtendedVisibilityTimeoutNotTheOriginal.cs` |
| `sqs.fifo-group-id-non-ascii-letter-or-symbol-rejected` | `8105249` | ported | `Sqs/FifoGroupIdNonAsciiLetterOrSymbolRejected.cs` |
| `sqs.fifo-group-isolation` | `4df2823` | ported | `Sqs/FifoGroupIsolation.cs` |
| `sqs.fifo-group-less-send-rejected-without-consuming-its-deduplication-id` | `4df2823` | ported | `Sqs/FifoGroupLessSendRejectedWithoutConsumingItsDeduplicationId.cs` |
| `sqs.fifo-group-natural-visibility-expiry-keeps-group-held-and-redelivers-same-head` | `4df2823` | ported | `Sqs/FifoGroupNaturalVisibilityExpiryKeepsGroupHeldAndRedeliversSameHead.cs` |
| `sqs.fifo-group-released-by-zero-visibility-redelivers-its-head-first` | `763441b` | ported | `Sqs/FifoGroupReleasedByZeroVisibilityRedeliversItsHeadFirst.cs` |
| `sqs.fifo-group-stays-held-until-a-ten-entry-delete-batch-releases-its-next-message` | `f50b34c` | ported | `Sqs/FifoGroupStaysHeldUntilATenEntryDeleteBatchReleasesItsNextMessage.cs` |
| `sqs.fifo-invalid-retry-under-a-live-dedup-id-rejected-and-original-kept` | `763441b` | ported | `Sqs/FifoInvalidRetryUnderALiveDedupIdRejectedAndOriginalKept.cs` |
| `sqs.fifo-list-valued-attribute-refusal-leaves-its-deduplication-ids-unclaimed` | `8105249` | ported | `Sqs/FifoListValuedAttributeRefusalLeavesItsDeduplicationIdsUnclaimed.cs` |
| `sqs.fifo-message-attribute-digest-sensitivity-across-types` | `abd0811` | ported | `Sqs/FifoMessageAttributeDigestSensitivityAcrossTypes.cs` |
| `sqs.fifo-message-group-held-by-one-concurrent-receiver-at-a-time` | `4df2823` | ported | `Sqs/FifoMessageGroupHeldByOneConcurrentReceiverAtATime.cs` |
| `sqs.fifo-message-id-is-assigned-per-accepted-message-and-reaches-the-consumer` | `8105249` | ported | `Sqs/FifoMessageIdIsAssignedPerAcceptedMessageAndReachesTheConsumer.cs` |
| `sqs.fifo-mid-batch-delete-keeps-group-held-then-releases-the-rest-in-order` | `763441b` | ported | `Sqs/FifoMidBatchDeleteKeepsGroupHeldThenReleasesTheRestInOrder.cs` |
| `sqs.fifo-missing-group-id` | `4df2823` | ported | `Sqs/FifoMissingGroupId.cs` |
| `sqs.fifo-missing-message-group-id-rejected` | `4df2823` | ported | `Sqs/FifoMissingMessageGroupIdRejected.cs` |
| `sqs.fifo-mixed-group-receive-returns-each-group-as-an-in-order-head` | `763441b` | ported | `Sqs/FifoMixedGroupReceiveReturnsEachGroupAsAnInOrderHead.cs` |
| `sqs.fifo-ordering` | `4df2823` | ported | `Sqs/FifoOrdering.cs` |
| `sqs.fifo-per-group-order-preserved-under-concurrent-receivers` | `4df2823` | ported | `Sqs/FifoPerGroupOrderPreservedUnderConcurrentReceivers.cs` |
| `sqs.fifo-per-message-delay-seconds-rejected` | `4df2823` | ported | `Sqs/FifoPerMessageDelaySecondsRejected.cs` |
| `sqs.fifo-producer-retry-after-later-sends-keeps-group-order-and-delivers-once` | `763441b` | ported | `Sqs/FifoProducerRetryAfterLaterSendsKeepsGroupOrderAndDeliversOnce.cs` |
| `sqs.fifo-producer-retry-while-head-in-flight-adds-no-copy-and-keeps-group-held` | `763441b` | ported | `Sqs/FifoProducerRetryWhileHeadInFlightAddsNoCopyAndKeepsGroupHeld.cs` |
| `sqs.fifo-producer-retry-with-same-dedup-id-keeps-group-order` | `763441b` | ported | `Sqs/FifoProducerRetryWithSameDedupIdKeepsGroupOrder.cs` |
| `sqs.fifo-purge-releases-a-group-whose-head-was-in-flight` | `8105249` | ported | `Sqs/FifoPurgeReleasesAGroupWhoseHeadWasInFlight.cs` |
| `sqs.fifo-queue-attribute-in-upper-case-creates-an-ordered-fifo-queue` | `8105249` | ported | `Sqs/FifoQueueAttributeInUpperCaseCreatesAnOrderedFifoQueue.cs` |
| `sqs.fifo-queue-attribute-non-boolean-value-rejected-and-creates-nothing` | `8105249` | ported | `Sqs/FifoQueueAttributeNonBooleanValueRejectedAndCreatesNothing.cs` |
| `sqs.fifo-queue-moves-an-exact-multibyte-message-and-the-deleted-fifo-queue-is-gone` | `4df2823` | ported | `Sqs/FifoQueueMovesAnExactMultibyteMessageAndTheDeletedFifoQueueIsGone.cs` |
| `sqs.fifo-receive-attempt-id-stops-replaying-after-its-five-minute-window` | `8105249` | ported | `Sqs/FifoReceiveAttemptIdStopsReplayingAfterItsFiveMinuteWindow.cs` |
| `sqs.fifo-receive-attempt-retry-after-visibility-expiry-rejected` | `8105249` | ported | `Sqs/FifoReceiveAttemptRetryAfterVisibilityExpiryRejected.cs` |
| `sqs.fifo-receive-attempt-retry-with-changed-receive-parameters-rejected` | `8105249` | ported | `Sqs/FifoReceiveAttemptRetryWithChangedReceiveParametersRejected.cs` |
| `sqs.fifo-receive-batch-keeps-each-group-in-send-order` | `763441b` | ported | `Sqs/FifoReceiveBatchKeepsEachGroupInSendOrder.cs` |
| `sqs.fifo-receive-cannot-select-a-message-group-by-naming-it` | `8105249` | ported | `Sqs/FifoReceiveCannotSelectAMessageGroupByNamingIt.cs` |
| `sqs.fifo-receive-request-attempt-id-is-scoped-to-its-own-queue` | `8105249` | ported | `Sqs/FifoReceiveRequestAttemptIdIsScopedToItsOwnQueue.cs` |
| `sqs.fifo-receive-request-attempt-id-replays-batch` | `4df2823` | ported | `Sqs/FifoReceiveRequestAttemptIdReplaysBatch.cs` |
| `sqs.fifo-receive-returns-each-groups-next-messages-as-a-contiguous-run` | `763441b` | ported | `Sqs/FifoReceiveReturnsEachGroupsNextMessagesAsAContiguousRun.cs` |
| `sqs.fifo-receive-returns-each-message-group-as-one-contiguous-ordered-run` | `763441b` | ported | `Sqs/FifoReceiveReturnsEachMessageGroupAsOneContiguousOrderedRun.cs` |
| `sqs.fifo-redrive-into-its-source-within-the-deduplication-window-delivers-fresh-copies` | `f50b34c` | ported | `Sqs/FifoRedriveIntoItsSourceWithinTheDeduplicationWindowDeliversFreshCopies.cs` |
| `sqs.fifo-retry-sent-while-the-original-is-delayed-adds-no-copy` | `f50b34c` | ported | `Sqs/FifoRetrySentWhileTheOriginalIsDelayedAddsNoCopy.cs` |
| `sqs.fifo-send-batch-entry-without-dedup-id-rejected-until-content-dedup-enabled` | `763441b` | ported | `Sqs/FifoSendBatchEntryWithoutDedupIdRejectedUntilContentDedupEnabled.cs` |
| `sqs.fifo-send-message-batch-retry-returns-original-ids-and-appends-only-new-entries` | `763441b` | ported | `Sqs/FifoSendMessageBatchRetryReturnsOriginalIdsAndAppendsOnlyNewEntries.cs` |
| `sqs.fifo-send-message-batch-shared-dedup-id-first-entry-wins` | `4df2823` | ported | `Sqs/FifoSendMessageBatchSharedDedupIdFirstEntryWins.cs` |
| `sqs.fifo-send-refused-for-an-untyped-attribute-leaves-its-deduplication-id-unused` | `8105249` | ported | `Sqs/FifoSendRefusedForAnUntypedAttributeLeavesItsDeduplicationIdUnused.cs` |
| `sqs.fifo-send-retried-through-a-batch-entry-returns-the-original-message-and-adds-no-copy` | `763441b` | ported | `Sqs/FifoSendRetriedThroughABatchEntryReturnsTheOriginalMessageAndAddsNoCopy.cs` |
| `sqs.fifo-send-with-empty-message-group-id-rejected` | `763441b` | ported | `Sqs/FifoSendWithEmptyMessageGroupIdRejected.cs` |
| `sqs.fifo-send-without-dedup-id-fails` | `4df2823` | ported | `Sqs/FifoSendWithoutDedupIdFails.cs` |
| `sqs.fifo-send-without-message-group-id-rejected-and-group-stream-unchanged` | `4df2823` | ported | `Sqs/FifoSendWithoutMessageGroupIdRejectedAndGroupStreamUnchanged.cs` |
| `sqs.fifo-sequence-number-monotonic-within-group` | `4df2823` | ported | `Sqs/FifoSequenceNumberMonotonicWithinGroup.cs` |
| `sqs.fifo-throughput-limit-per-message-group-requires-message-group-scope-rejected` | `4df2823` | ported | `Sqs/FifoThroughputLimitPerMessageGroupRequiresMessageGroupScopeRejected.cs` |
| `sqs.fifo-token-ids-limited-to-128-printable-characters-rejected` | `4df2823` | ported | `Sqs/FifoTokenIdsLimitedTo128PrintableCharactersRejected.cs` |
| `sqs.fifo-twenty-group-head-of-line-isolation-at-volume` | `4df2823` | ported | `Sqs/FifoTwentyGroupHeadOfLineIsolationAtVolume.cs` |
| `sqs.fifo-zero-visibility-receive-releases-the-group-and-redelivers-the-same-head` | `763441b` | ported | `Sqs/FifoZeroVisibilityReceiveReleasesTheGroupAndRedeliversTheSameHead.cs` |
| `sqs.forty-quarter-megabyte-messages-retained-and-drained-intact` | `f50b34c` | ported | `Sqs/FortyQuarterMegabyteMessagesRetainedAndDrainedIntact.cs` |
| `sqs.get-queue-attributes-invalid-attribute-name` | `4df2823` | ported | `Sqs/GetQueueAttributesInvalidAttributeName.cs` |
| `sqs.get-queue-attributes-invalid-attribute-name-rejected` | `4df2823` | ported | `Sqs/GetQueueAttributesInvalidAttributeNameRejected.cs` |
| `sqs.get-queue-attributes-returns-each-attribute-create-queue-set` | `abd0811` | ported | `Sqs/GetQueueAttributesReturnsEachAttributeCreateQueueSet.cs` |
| `sqs.get-queue-attributes-unknown-name-among-valid-names-rejected` | `5861b92` | ported | `Sqs/GetQueueAttributesUnknownNameAmongValidNamesRejected.cs` |
| `sqs.get-queue-url-does-not-format-validate-the-name` | `4df2823` | ported | `Sqs/GetQueueUrlDoesNotFormatValidateTheName.cs` |
| `sqs.get-queue-url-with-the-owner-account-id-resolves-the-queue-and-a-missing-name-rejected` | `4df2823` | ported | `Sqs/GetQueueUrlWithTheOwnerAccountIdResolvesTheQueueAndAMissingNameRejected.cs` |
| `sqs.identity-policy-requesttag-condition-gates-create-queue` | `4df2823` | ported | `Sqs/IdentityPolicyRequesttagConditionGatesCreateQueue.cs` |
| `sqs.identity-policy-resourcetag-condition-gates-send-message` | `4df2823` | ported | `Sqs/IdentityPolicyResourcetagConditionGatesSendMessage.cs` |
| `sqs.immutable-queue-arn-mutation-rejected` | `4df2823` | ported | `Sqs/ImmutableQueueArnMutationRejected.cs` |
| `sqs.in-flight-count-drops-a-message-whose-visibility-window-ends` | `763441b` | ported | `Sqs/InFlightCountDropsAMessageWhoseVisibilityWindowEnds.cs` |
| `sqs.kms-data-key-reuse-period-bounds-rejected` | `abd0811` | not ported | KMS keys |
| `sqs.kms-key-permission-gates-send-message` | `abd0811` | not ported | KMS keys |
| `sqs.list-dead-letter-source-queues-on-a-deleted-queue-rejected` | `abd0811` | ported | `Sqs/ListDeadLetterSourceQueuesOnADeletedQueueRejected.cs` |
| `sqs.list-dead-letter-source-queues-paginates` | `4df2823` | ported | `Sqs/ListDeadLetterSourceQueuesPaginates.cs` |
| `sqs.list-dead-letter-source-queues-reflects-redrive-policy` | `4df2823` | ported | `Sqs/ListDeadLetterSourceQueuesReflectsRedrivePolicy.cs` |
| `sqs.list-message-move-tasks-default-page-holds-only-the-newest-task` | `763441b` | ported | `Sqs/ListMessageMoveTasksDefaultPageHoldsOnlyTheNewestTask.cs` |
| `sqs.list-message-move-tasks-default-returns-only-the-newest-task` | `763441b` | ported | `Sqs/ListMessageMoveTasksDefaultReturnsOnlyTheNewestTask.cs` |
| `sqs.list-message-move-tasks-defaults-to-the-most-recent-task` | `763441b` | ported | `Sqs/ListMessageMoveTasksDefaultsToTheMostRecentTask.cs` |
| `sqs.list-message-move-tasks-max-results-out-of-range-rejected` | `4df2823` | ported | `Sqs/ListMessageMoveTasksMaxResultsOutOfRangeRejected.cs` |
| `sqs.list-queue-tags-by-bare-queue-name-reads-the-queues-tags` | `763441b` | ported | `Sqs/ListQueueTagsByBareQueueNameReadsTheQueuesTags.cs` |
| `sqs.list-queues-max-results-paginates-with-next-token` | `4df2823` | ported | `Sqs/ListQueuesMaxResultsPaginatesWithNextToken.cs` |
| `sqs.list-queues-next-token-under-another-prefix-rejected` | `8105249` | ported | `Sqs/ListQueuesNextTokenUnderAnotherPrefixRejected.cs` |
| `sqs.list-queues-pagination-bad-input-rejected` | `4df2823` | ported | `Sqs/ListQueuesPaginationBadInputRejected.cs` |
| `sqs.list-queues-prefix-matches-only-at-start` | `4df2823` | ported | `Sqs/ListQueuesPrefixMatchesOnlyAtStart.cs` |
| `sqs.list-queues-prefix-wildcard-or-overlong-lists-nothing-and-is-not-refused` | `8105249` | ported | `Sqs/ListQueuesPrefixWildcardOrOverlongListsNothingAndIsNotRefused.cs` |
| `sqs.list-queues-without-max-results-omits-next-token` | `4df2823` | ported | `Sqs/ListQueuesWithoutMaxResultsOmitsNextToken.cs` |
| `sqs.long-poll-blocks-on-empty` | `4df2823` | ported | `Sqs/LongPollBlocksOnEmpty.cs` |
| `sqs.long-poll-dequeues-every-message-one-per-call-until-all-are-in-flight` | `763441b` | ported | `Sqs/LongPollDequeuesEveryMessageOnePerCallUntilAllAreInFlight.cs` |
| `sqs.long-poll-drain-answers-every-receive-until-the-queue-is-empty` | `763441b` | ported | `Sqs/LongPollDrainAnswersEveryReceiveUntilTheQueueIsEmpty.cs` |
| `sqs.long-poll-in-progress-receives-a-message-released-by-a-zero-visibility-change` | `8105249` | ported | `Sqs/LongPollInProgressReceivesAMessageReleasedByAZeroVisibilityChange.cs` |
| `sqs.long-poll-on-a-locked-fifo-group-returns-the-successor-once-the-head-is-deleted` | `763441b` | ported | `Sqs/LongPollOnALockedFifoGroupReturnsTheSuccessorOnceTheHeadIsDeleted.cs` |
| `sqs.long-poll-on-held-fifo-group-returns-next-message-once-head-is-deleted` | `763441b` | ported | `Sqs/LongPollOnHeldFifoGroupReturnsNextMessageOnceHeadIsDeleted.cs` |
| `sqs.long-poll-over-only-hidden-messages-waits-out-its-wait-time` | `763441b` | ported | `Sqs/LongPollOverOnlyHiddenMessagesWaitsOutItsWaitTime.cs` |
| `sqs.long-poll-returns-immediately-when-message-already-available` | `4df2823` | ported | `Sqs/LongPollReturnsImmediatelyWhenMessageAlreadyAvailable.cs` |
| `sqs.long-poll-wakes-when-delay-or-visibility-expires` | `4df2823` | ported | `Sqs/LongPollWakesWhenDelayOrVisibilityExpires.cs` |
| `sqs.long-polling-returns-fast` | `4df2823` | ported | `Sqs/LongPollingReturnsFast.cs` |
| `sqs.long-polling-wakes-on-message-arrival` | `4df2823` | ported | `Sqs/LongPollingWakesOnMessageArrival.cs` |
| `sqs.lowered-max-receive-count-dead-letters-an-overcounted-message-on-its-next-receive` | `8105249` | ported | `Sqs/LoweredMaxReceiveCountDeadLettersAnOvercountedMessageOnItsNextReceive.cs` |
| `sqs.max-message-size` | `4df2823` | ported | `Sqs/MaxMessageSize.cs` |
| `sqs.max-message-size-lowered-spares-already-enqueued-messages` | `4df2823` | ported | `Sqs/MaxMessageSizeLoweredSparesAlreadyEnqueuedMessages.cs` |
| `sqs.max-size-message-body-round-trip` | `4df2823` | ported | `Sqs/MaxSizeMessageBodyRoundTrip.cs` |
| `sqs.maximum-message-size-is-a-byte-boundary-not-a-character-count` | `4df2823` | ported | `Sqs/MaximumMessageSizeIsAByteBoundaryNotACharacterCount.cs` |
| `sqs.md5-of-message-attributes` | `4df2823` | ported | `Sqs/Md5OfMessageAttributes.cs` |
| `sqs.message-attribute-data-type-prefix-is-case-sensitive-rejected` | `8105249` | ported | `Sqs/MessageAttributeDataTypePrefixIsCaseSensitiveRejected.cs` |
| `sqs.message-attribute-name-rules-rejected` | `4df2823` | ported | `Sqs/MessageAttributeNameRulesRejected.cs` |
| `sqs.message-attribute-names-differing-only-in-case-are-distinct` | `4df2823` | ported | `Sqs/MessageAttributeNamesDifferingOnlyInCaseAreDistinct.cs` |
| `sqs.message-attribute-type-and-number-value-validated` | `4df2823` | ported | `Sqs/MessageAttributeTypeAndNumberValueValidated.cs` |
| `sqs.message-attribute-type-length-bounds-rejected` | `4df2823` | ported | `Sqs/MessageAttributeTypeLengthBoundsRejected.cs` |
| `sqs.message-attribute-type-with-surrounding-whitespace-rejected` | `8105249` | ported | `Sqs/MessageAttributeTypeWithSurroundingWhitespaceRejected.cs` |
| `sqs.message-attribute-type-without-a-dot-before-its-label-rejected` | `8105249` | ported | `Sqs/MessageAttributeTypeWithoutADotBeforeItsLabelRejected.cs` |
| `sqs.message-attribute-value-in-the-wrong-field-for-its-data-type-rejected` | `4df2823` | ported | `Sqs/MessageAttributeValueInTheWrongFieldForItsDataTypeRejected.cs` |
| `sqs.message-attribute-with-both-value-fields-rejected` | `8105249` | ported | `Sqs/MessageAttributeWithBothValueFieldsRejected.cs` |
| `sqs.message-attributes-round-trip-types` | `4df2823` | ported | `Sqs/MessageAttributesRoundTripTypes.cs` |
| `sqs.message-attributes-round-trip-with-md5` | `4df2823` | ported | `Sqs/MessageAttributesRoundTripWithMd5.cs` |
| `sqs.message-attributes-roundtrip` | `4df2823` | ported | `Sqs/MessageAttributesRoundtrip.cs` |
| `sqs.message-calls-resolve-a-bare-queue-name-given-as-queue-url` | `763441b` | ported | `Sqs/MessageCallsResolveABareQueueNameGivenAsQueueUrl.cs` |
| `sqs.message-digests-recomputed-from-the-documented-canonical-encoding` | `4df2823` | ported | `Sqs/MessageDigestsRecomputedFromTheDocumentedCanonicalEncoding.cs` |
| `sqs.message-move-task-across-regions-rejected` | `4df2823` | ported | `Sqs/MessageMoveTaskAcrossRegionsRejected.cs` |
| `sqs.message-move-task-completes-and-drains-dlq` | `4df2823` | ported | `Sqs/MessageMoveTaskCompletesAndDrainsDlq.cs` |
| `sqs.message-move-task-redrive-assigns-new-message-id-and-sent-timestamp` | `4df2823` | ported | `Sqs/MessageMoveTaskRedriveAssignsNewMessageIdAndSentTimestamp.cs` |
| `sqs.message-move-task-redrives-dlq-back-to-source` | `4df2823` | ported | `Sqs/MessageMoveTaskRedrivesDlqBackToSource.cs` |
| `sqs.message-move-task-returns-a-dead-lettered-message-with-its-typed-attributes-and-digest` | `f50b34c` | ported | `Sqs/MessageMoveTaskReturnsADeadLetteredMessageWithItsTypedAttributesAndDigest.cs` |
| `sqs.message-retention-period-expires-old-messages` | `4df2823` | ported | `Sqs/MessageRetentionPeriodExpiresOldMessages.cs` |
| `sqs.message-retention-period-expires-undeleted-message` | `4df2823` | ported | `Sqs/MessageRetentionPeriodExpiresUndeletedMessage.cs` |
| `sqs.message-sealed-under-a-symmetric-key-stays-receivable-after-an-asymmetric-key-swap` | `8105249` | not ported | KMS keys |
| `sqs.message-size-counts-attribute-name-type-and-value` | `4df2823` | ported | `Sqs/MessageSizeCountsAttributeNameTypeAndValue.cs` |
| `sqs.message-system-attribute-other-than-aws-trace-header-rejected` | `4df2823` | ported | `Sqs/MessageSystemAttributeOtherThanAwsTraceHeaderRejected.cs` |
| `sqs.message-timer` | `4df2823` | ported | `Sqs/MessageTimer.cs` |
| `sqs.more-than-ten-message-attributes-rejected` | `4df2823` | ported | `Sqs/MoreThanTenMessageAttributesRejected.cs` |
| `sqs.nonexistent-queue` | `4df2823` | ported | `Sqs/NonexistentQueue.cs` |
| `sqs.number-attribute-outside-its-magnitude-range-rejected` | `763441b` | ported | `Sqs/NumberAttributeOutsideItsMagnitudeRangeRejected.cs` |
| `sqs.number-attribute-reads-back-normalized-and-its-digest-follows` | `763441b` | ported | `Sqs/NumberAttributeReadsBackNormalizedAndItsDigestFollows.cs` |
| `sqs.numeric-message-attribute-precision-preserved` | `4df2823` | ported | `Sqs/NumericMessageAttributePrecisionPreserved.cs` |
| `sqs.one-second-call-wait-overrides-twenty-second-queue-wait` | `763441b` | ported | `Sqs/OneSecondCallWaitOverridesTwentySecondQueueWait.cs` |
| `sqs.op-cancel-unknown-move-task-rejected` | `4df2823` | ported | `Sqs/OpCancelUnknownMoveTaskRejected.cs` |
| `sqs.op-delay-seconds-out-of-range-rejected` | `4df2823` | ported | `Sqs/OpDelaySecondsOutOfRangeRejected.cs` |
| `sqs.op-fifo-attributes-on-standard-queue-rejected` | `4df2823` | ported | `Sqs/OpFifoAttributesOnStandardQueueRejected.cs` |
| `sqs.op-message-move-task-on-non-dlq-rejected` | `4df2823` | ported | `Sqs/OpMessageMoveTaskOnNonDlqRejected.cs` |
| `sqs.op-queue-name-validation-rejected` | `4df2823` | ported | `Sqs/OpQueueNameValidationRejected.cs` |
| `sqs.op-receive-message-param-bounds-rejected` | `4df2823` | ported | `Sqs/OpReceiveMessageParamBoundsRejected.cs` |
| `sqs.op-send-message-oversize-rejected` | `4df2823` | ported | `Sqs/OpSendMessageOversizeRejected.cs` |
| `sqs.op-tag-and-permission-validation-rejected` | `4df2823` | ported | `Sqs/OpTagAndPermissionValidationRejected.cs` |
| `sqs.op-visibility-timeout-out-of-range-rejected` | `4df2823` | ported | `Sqs/OpVisibilityTimeoutOutOfRangeRejected.cs` |
| `sqs.operations-fail-after-delete` | `4df2823` | ported | `Sqs/OperationsFailAfterDelete.cs` |
| `sqs.overly-permissive-cross-account-receive-denied` | `4df2823` | ported | `Sqs/OverlyPermissiveCrossAccountReceiveDenied.cs` |
| `sqs.overly-permissive-delete-queue-without-permission-denied` | `4df2823` | ported | `Sqs/OverlyPermissiveDeleteQueueWithoutPermissionDenied.cs` |
| `sqs.overly-permissive-send-without-permission-denied` | `4df2823` | ported | `Sqs/OverlyPermissiveSendWithoutPermissionDenied.cs` |
| `sqs.per-message-delay-seconds-overrides-queue-delay-both-directions` | `4df2823` | ported | `Sqs/PerMessageDelaySecondsOverridesQueueDelayBothDirections.cs` |
| `sqs.permission-operations-on-a-deleted-queue-rejected` | `abd0811` | ported | `Sqs/PermissionOperationsOnADeletedQueueRejected.cs` |
| `sqs.policy-principal-cap-per-statement-admits-split-fifty-two-and-rejects-fifty-one-in-one` | `8105249` | ported | `Sqs/PolicyPrincipalCapPerStatementAdmitsSplitFiftyTwoAndRejectsFiftyOneInOne.cs` |
| `sqs.policy-principal-limit-counts-distinct-principals` | `5861b92` | ported | `Sqs/PolicyPrincipalLimitCountsDistinctPrincipals.cs` |
| `sqs.purge-empties` | `4df2823` | ported | `Sqs/PurgeEmpties.cs` |
| `sqs.purge-of-an-empty-queue-still-starts-its-sixty-second-window-rejected` | `763441b` | known gap: Validation | `Sqs/PurgeOfAnEmptyQueueStillStartsItsSixtySecondWindowRejected.cs` |
| `sqs.purge-queue-discards-a-message-still-under-its-delay-timer` | `8105249` | ported | `Sqs/PurgeQueueDiscardsAMessageStillUnderItsDelayTimer.cs` |
| `sqs.purge-queue-discards-in-flight-messages` | `4df2823` | ported | `Sqs/PurgeQueueDiscardsInFlightMessages.cs` |
| `sqs.purge-queue-in-progress-rejected` | `4df2823` | known gap: Validation | `Sqs/PurgeQueueInProgressRejected.cs` |
| `sqs.purge-queue-on-a-deleted-queue-rejected` | `abd0811` | ported | `Sqs/PurgeQueueOnADeletedQueueRejected.cs` |
| `sqs.purge-queue-path-only-word-account-url-refused` | `5861b92` | known gap: Validation | `Sqs/PurgeQueuePathOnlyWordAccountUrlRefused.cs` |
| `sqs.purge-queue-removes-all-messages` | `4df2823` | ported | `Sqs/PurgeQueueRemovesAllMessages.cs` |
| `sqs.purge-queue-resets-the-fifo-dedup-cache` | `4df2823` | ported | `Sqs/PurgeQueueResetsTheFifoDedupCache.cs` |
| `sqs.purge-queue-succeeds-again-once-its-60-second-cooldown-elapses` | `f50b34c` | known gap: Validation | `Sqs/PurgeQueueSucceedsAgainOnceIts60SecondCooldownElapses.cs` |
| `sqs.query-and-json-protocol-clients-share-one-queue` | `4df2823` | ported | `Sqs/QueryAndJsonProtocolClientsShareOneQueue.cs` |
| `sqs.query-compatible-error-carriers-differ-by-consumer-rejected` | `4df2823` | not ported | Lambda functions, with IAM roles |
| `sqs.query-protocol-refusals-are-xml-error-responses-rejected` | `4df2823` | ported | `Sqs/QueryProtocolRefusalsAreXmlErrorResponsesRejected.cs` |
| `sqs.queue-arn-and-get-queue-url-consistency` | `4df2823` | ported | `Sqs/QueueArnAndGetQueueUrlConsistency.cs` |
| `sqs.queue-arn-carries-the-creation-region` | `4df2823` | ported | `Sqs/QueueArnCarriesTheCreationRegion.cs` |
| `sqs.queue-arn-stable-round-trip` | `4df2823` | ported | `Sqs/QueueArnStableRoundTrip.cs` |
| `sqs.queue-attribute-range-bounds-rejected` | `4df2823` | ported | `Sqs/QueueAttributeRangeBoundsRejected.cs` |
| `sqs.queue-attributes-roundtrip` | `4df2823` | ported | `Sqs/QueueAttributesRoundtrip.cs` |
| `sqs.queue-create-idempotent-same-attributes` | `4df2823` | ported | `Sqs/QueueCreateIdempotentSameAttributes.cs` |
| `sqs.queue-delay-change-is-retroactive-for-fifo-but-not-standard` | `4df2823` | ported | `Sqs/QueueDelayChangeIsRetroactiveForFifoButNotStandard.cs` |
| `sqs.queue-delay-seconds-attribute-bounds-rejected` | `4df2823` | ported | `Sqs/QueueDelaySecondsAttributeBoundsRejected.cs` |
| `sqs.queue-deleted-recently-on-fast-recreate-rejected` | `4df2823` | known gap: Validation | `Sqs/QueueDeletedRecentlyOnFastRecreateRejected.cs` |
| `sqs.queue-level-wait-time` | `4df2823` | ported | `Sqs/QueueLevelWaitTime.cs` |
| `sqs.queue-level-wait-time-wakes-on-arrival` | `4df2823` | ported | `Sqs/QueueLevelWaitTimeWakesOnArrival.cs` |
| `sqs.queue-moves-a-batch-of-exact-messages-and-the-deleted-queue-refuses-batch-calls` | `4df2823` | ported | `Sqs/QueueMovesABatchOfExactMessagesAndTheDeletedQueueRefusesBatchCalls.cs` |
| `sqs.queue-moves-an-exact-message-and-the-deleted-queue-is-gone` | `4df2823` | ported | `Sqs/QueueMovesAnExactMessageAndTheDeletedQueueIsGone.cs` |
| `sqs.queue-name-eighty-character-boundary-rejected` | `4df2823` | ported | `Sqs/QueueNameEightyCharacterBoundaryRejected.cs` |
| `sqs.queue-name-exists` | `4df2823` | ported | `Sqs/QueueNameExists.cs` |
| `sqs.queue-name-exists-conflicting-attributes-rejected` | `4df2823` | ported | `Sqs/QueueNameExistsConflictingAttributesRejected.cs` |
| `sqs.queue-name-resolution-is-case-sensitive-and-exact` | `4df2823` | ported | `Sqs/QueueNameResolutionIsCaseSensitiveAndExact.cs` |
| `sqs.queue-policy-action-names-outside-the-sqs-action-list-rejected` | `4df2823` | ported | `Sqs/QueuePolicyActionNamesOutsideTheSqsActionListRejected.cs` |
| `sqs.queue-policy-attribute-normalizes-principal-and-clears` | `4df2823` | ported | `Sqs/QueuePolicyAttributeNormalizesPrincipalAndClears.cs` |
| `sqs.queue-policy-explicit-deny-blocks-send` | `4df2823` | ported | `Sqs/QueuePolicyExplicitDenyBlocksSend.cs` |
| `sqs.queue-policy-naming-nonexistent-principal-rejected` | `4df2823` | ported | `Sqs/QueuePolicyNamingNonexistentPrincipalRejected.cs` |
| `sqs.queue-policy-naming-the-same-queue-name-in-another-region-grants-nothing` | `4df2823` | ported | `Sqs/QueuePolicyNamingTheSameQueueNameInAnotherRegionGrantsNothing.cs` |
| `sqs.queue-policy-org-perimeter-and-principal-is-aws-service-conditions` | `5861b92` | known gap: Other | `Sqs/QueuePolicyOrgPerimeterAndPrincipalIsAwsServiceConditions.cs` |
| `sqs.queue-policy-principal-tag-condition-gates-send` | `4df2823` | ported | `Sqs/QueuePolicyPrincipalTagConditionGatesSend.cs` |
| `sqs.queue-policy-send-grant-does-not-authorize-receive-or-delete` | `4df2823` | ported | `Sqs/QueuePolicySendGrantDoesNotAuthorizeReceiveOrDelete.cs` |
| `sqs.queue-policy-source-arn-condition-denies-a-direct-caller` | `4df2823` | ported | `Sqs/QueuePolicySourceArnConditionDeniesADirectCaller.cs` |
| `sqs.queue-policy-source-ip-condition-deny-rejects-send-outside-the-range` | `763441b` | ported | `Sqs/QueuePolicySourceIpConditionDenyRejectsSendOutsideTheRange.cs` |
| `sqs.queue-policy-statement-for-another-queue-grants-nothing` | `4df2823` | ported | `Sqs/QueuePolicyStatementForAnotherQueueGrantsNothing.cs` |
| `sqs.queue-that-is-its-own-dead-letter-queue-keeps-an-exhausted-message-receivable` | `f50b34c` | ported | `Sqs/QueueThatIsItsOwnDeadLetterQueueKeepsAnExhaustedMessageReceivable.cs` |
| `sqs.queue-url-from-another-region-not-served-rejected` | `4df2823` | ported | `Sqs/QueueUrlFromAnotherRegionNotServedRejected.cs` |
| `sqs.queue-url-with-a-trailing-slash-addresses-the-same-queue` | `763441b` | ported | `Sqs/QueueUrlWithATrailingSlashAddressesTheSameQueue.cs` |
| `sqs.queue-url-with-an-extra-path-segment-rejected` | `763441b` | ported | `Sqs/QueueUrlWithAnExtraPathSegmentRejected.cs` |
| `sqs.queue-visibility-timeout-change-spares-in-flight-messages` | `4df2823` | ported | `Sqs/QueueVisibilityTimeoutChangeSparesInFlightMessages.cs` |
| `sqs.random-body-roundtrip` | `4df2823` | ported | `Sqs/RandomBodyRoundtrip.cs` |
| `sqs.raw-json-post-missing-target-or-mismatched-content-type-rejected` | `4df2823` | ported | `Sqs/RawJsonPostMissingTargetOrMismatchedContentTypeRejected.cs` |
| `sqs.receipt-handle-changes-per-receive` | `4df2823` | ported | `Sqs/ReceiptHandleChangesPerReceive.cs` |
| `sqs.receipt-handle-from-a-deleted-queue-incarnation-rejected` | `4df2823` | ported | `Sqs/ReceiptHandleFromADeletedQueueIncarnationRejected.cs` |
| `sqs.receipt-handle-from-another-queue-rejected` | `4df2823` | ported | `Sqs/ReceiptHandleFromAnotherQueueRejected.cs` |
| `sqs.receipt-handle-padded-past-1024-characters-still-acts-on-its-message` | `5861b92` | ported | `Sqs/ReceiptHandlePaddedPast1024CharactersStillActsOnItsMessage.cs` |
| `sqs.receive-count-and-first-receive-timestamp-invariants-across-redeliveries` | `4df2823` | ported | `Sqs/ReceiveCountAndFirstReceiveTimestampInvariantsAcrossRedeliveries.cs` |
| `sqs.receive-count-increments` | `4df2823` | ported | `Sqs/ReceiveCountIncrements.cs` |
| `sqs.receive-denied-by-queue-policy-neither-hides-nor-counts-the-message-rejected` | `8105249` | ported | `Sqs/ReceiveDeniedByQueuePolicyNeitherHidesNorCountsTheMessageRejected.cs` |
| `sqs.receive-hides` | `4df2823` | ported | `Sqs/ReceiveHides.cs` |
| `sqs.receive-max-messages` | `4df2823` | ported | `Sqs/ReceiveMaxMessages.cs` |
| `sqs.receive-message-attribute-name-wildcard-selects-by-name-prefix` | `4df2823` | ported | `Sqs/ReceiveMessageAttributeNameWildcardSelectsByNamePrefix.cs` |
| `sqs.receive-message-attribute-names-star-all-dot-star-select-the-same-set` | `abd0811` | ported | `Sqs/ReceiveMessageAttributeNamesStarAllDotStarSelectTheSameSet.cs` |
| `sqs.receive-message-attribute-names-wrong-json-type-rejected` | `abd0811` | ported | `Sqs/ReceiveMessageAttributeNamesWrongJsonTypeRejected.cs` |
| `sqs.receive-message-attribute-selectivity` | `4df2823` | ported | `Sqs/ReceiveMessageAttributeSelectivity.cs` |
| `sqs.receive-message-given-the-queue-arn-rejected-without-hiding-a-message` | `763441b` | ported | `Sqs/ReceiveMessageGivenTheQueueArnRejectedWithoutHidingAMessage.cs` |
| `sqs.receive-message-ignores-a-system-attribute-name-outside-the-enum` | `5861b92` | ported | `Sqs/ReceiveMessageIgnoresASystemAttributeNameOutsideTheEnum.cs` |
| `sqs.receive-message-max-number-zero-rejected` | `5861b92` | ported | `Sqs/ReceiveMessageMaxNumberZeroRejected.cs` |
| `sqs.receive-message-respects-max-number-of-messages-cap` | `4df2823` | ported | `Sqs/ReceiveMessageRespectsMaxNumberOfMessagesCap.cs` |
| `sqs.receive-message-visibility-timeout-override-per-call` | `4df2823` | ported | `Sqs/ReceiveMessageVisibilityTimeoutOverridePerCall.cs` |
| `sqs.receive-request-attempt-id-not-retryable-after-batch-modified-rejected` | `4df2823` | ported | `Sqs/ReceiveRequestAttemptIdNotRetryableAfterBatchModifiedRejected.cs` |
| `sqs.receive-request-attempt-id-replay-resets-visibility-timeout` | `4df2823` | ported | `Sqs/ReceiveRequestAttemptIdReplayResetsVisibilityTimeout.cs` |
| `sqs.receive-wait-time-below-zero-rejected` | `763441b` | ported | `Sqs/ReceiveWaitTimeBelowZeroRejected.cs` |
| `sqs.receive-wait-time-below-zero-rejected-beside-one-second-long-poll` | `763441b` | ported | `Sqs/ReceiveWaitTimeBelowZeroRejectedBesideOneSecondLongPoll.cs` |
| `sqs.receive-wait-time-twenty-long-polls-and-twenty-one-rejected` | `763441b` | ported | `Sqs/ReceiveWaitTimeTwentyLongPollsAndTwentyOneRejected.cs` |
| `sqs.receive-wait-time-zero-overrides-queue-default` | `4df2823` | ported | `Sqs/ReceiveWaitTimeZeroOverridesQueueDefault.cs` |
| `sqs.receive-with-zero-visibility-timeout-leaves-the-message-receivable-and-undeleted` | `763441b` | ported | `Sqs/ReceiveWithZeroVisibilityTimeoutLeavesTheMessageReceivableAndUndeleted.cs` |
| `sqs.receive-without-wait-time-short-polls-on-a-default-queue` | `763441b` | ported | `Sqs/ReceiveWithoutWaitTimeShortPollsOnADefaultQueue.cs` |
| `sqs.receives-before-a-redrive-policy-count-toward-its-max-receive-count` | `8105249` | ported | `Sqs/ReceivesBeforeARedrivePolicyCountTowardItsMaxReceiveCount.cs` |
| `sqs.recreated-queue-does-not-inherit-the-deleted-queues-policy` | `4df2823` | ported | `Sqs/RecreatedQueueDoesNotInheritTheDeletedQueuesPolicy.cs` |
| `sqs.redrive-allow-policy-by-queue-rejects-unlisted-source` | `4df2823` | ported | `Sqs/RedriveAllowPolicyByQueueRejectsUnlistedSource.cs` |
| `sqs.redrive-allow-policy-deny-all-rejects-dlq-association-rejected` | `4df2823` | ported | `Sqs/RedriveAllowPolicyDenyAllRejectsDlqAssociationRejected.cs` |
| `sqs.redrive-allow-policy-denyall-blocks-automatic-redrive-on-already-wired-source` | `4df2823` | ported | `Sqs/RedriveAllowPolicyDenyallBlocksAutomaticRedriveOnAlreadyWiredSource.cs` |
| `sqs.redrive-allow-policy-denyall-does-not-block-start-message-move-task` | `4df2823` | ported | `Sqs/RedriveAllowPolicyDenyallDoesNotBlockStartMessageMoveTask.cs` |
| `sqs.redrive-allow-policy-document-validation-rejected` | `4df2823` | ported | `Sqs/RedriveAllowPolicyDocumentValidationRejected.cs` |
| `sqs.redrive-policy-attached-later-dead-letters-a-message-already-past-its-max-receive-count` | `8105249` | ported | `Sqs/RedrivePolicyAttachedLaterDeadLettersAMessageAlreadyPastItsMaxReceiveCount.cs` |
| `sqs.redrive-policy-cleared-by-empty-string-unlinks-dlq` | `4df2823` | ported | `Sqs/RedrivePolicyClearedByEmptyStringUnlinksDlq.cs` |
| `sqs.redrive-policy-dlq-source-listing` | `4df2823` | ported | `Sqs/RedrivePolicyDlqSourceListing.cs` |
| `sqs.redrive-policy-dlq-type-mismatch-rejected` | `4df2823` | ported | `Sqs/RedrivePolicyDlqTypeMismatchRejected.cs` |
| `sqs.redrive-policy-max-receive-count-out-of-range-rejected` | `4df2823` | ported | `Sqs/RedrivePolicyMaxReceiveCountOutOfRangeRejected.cs` |
| `sqs.redrive-policy-missing-target-or-count-rejected` | `4df2823` | ported | `Sqs/RedrivePolicyMissingTargetOrCountRejected.cs` |
| `sqs.redriven-message-restarts-its-receive-count-and-dead-letters-again-at-maxreceivecount` | `4df2823` | ported | `Sqs/RedrivenMessageRestartsItsReceiveCountAndDeadLettersAgainAtMaxreceivecount.cs` |
| `sqs.remove-permission-label-in-another-case-rejected` | `763441b` | ported | `Sqs/RemovePermissionLabelInAnotherCaseRejected.cs` |
| `sqs.remove-permission-nonexistent-label-rejected` | `4df2823` | ported | `Sqs/RemovePermissionNonexistentLabelRejected.cs` |
| `sqs.repeated-short-polls-hand-out-every-message-exactly-once` | `763441b` | ported | `Sqs/RepeatedShortPollsHandOutEveryMessageExactlyOnce.cs` |
| `sqs.repeated-short-polls-receive-every-message-exactly-once-while-held` | `763441b` | ported | `Sqs/RepeatedShortPollsReceiveEveryMessageExactlyOnceWhileHeld.cs` |
| `sqs.retention-expiry-discards-an-in-flight-message` | `4df2823` | ported | `Sqs/RetentionExpiryDiscardsAnInFlightMessage.cs` |
| `sqs.same-name-queues-in-two-regions-hold-separate-messages` | `4df2823` | ported | `Sqs/SameNameQueuesInTwoRegionsHoldSeparateMessages.cs` |
| `sqs.sdk-create-cli-read-sqs` | `4df2823` | ported | `Sqs/SdkCreateCliReadSqs.cs` |
| `sqs.self-redrive-unlisted-in-the-queues-own-redrive-allow-policy-rejected` | `f50b34c` | ported | `Sqs/SelfRedriveUnlistedInTheQueuesOwnRedriveAllowPolicyRejected.cs` |
| `sqs.send-message-after-rekeying-to-an-rsa-key-rejected` | `8105249` | not ported | KMS keys |
| `sqs.send-message-attribute-missing-its-type-value-or-name-rejected` | `8105249` | ported | `Sqs/SendMessageAttributeMissingItsTypeValueOrNameRejected.cs` |
| `sqs.send-message-batch-content-based-dedup-collapses-entries-differing-only-in-attributes` | `763441b` | ported | `Sqs/SendMessageBatchContentBasedDedupCollapsesEntriesDifferingOnlyInAttributes.cs` |
| `sqs.send-message-batch-deduplication-id-entry-on-a-standard-queue-rejected` | `763441b` | ported | `Sqs/SendMessageBatchDeduplicationIdEntryOnAStandardQueueRejected.cs` |
| `sqs.send-message-batch-delay-seconds-applies-to-each-entry-alone` | `4df2823` | ported | `Sqs/SendMessageBatchDelaySecondsAppliesToEachEntryAlone.cs` |
| `sqs.send-message-batch-digests-each-entry-by-what-it-carries` | `f50b34c` | ported | `Sqs/SendMessageBatchDigestsEachEntryByWhatItCarries.cs` |
| `sqs.send-message-batch-duplicate-ids-rejected-atomically` | `4df2823` | ported | `Sqs/SendMessageBatchDuplicateIdsRejectedAtomically.cs` |
| `sqs.send-message-batch-entry-with-a-disallowed-attribute-character-fails-alone-rejected` | `f50b34c` | ported | `Sqs/SendMessageBatchEntryWithADisallowedAttributeCharacterFailsAloneRejected.cs` |
| `sqs.send-message-batch-entry-with-a-miscased-attribute-type-fails-alone-rejected` | `8105249` | ported | `Sqs/SendMessageBatchEntryWithAMiscasedAttributeTypeFailsAloneRejected.cs` |
| `sqs.send-message-batch-entry-with-an-incomplete-attribute-fails-alone-rejected` | `8105249` | ported | `Sqs/SendMessageBatchEntryWithAnIncompleteAttributeFailsAloneRejected.cs` |
| `sqs.send-message-batch-entry-with-an-invalid-attribute-character-fails-alone-rejected` | `f50b34c` | ported | `Sqs/SendMessageBatchEntryWithAnInvalidAttributeCharacterFailsAloneRejected.cs` |
| `sqs.send-message-batch-every-entry-invalid-answers-with-all-failed-rejected` | `5861b92` | ported | `Sqs/SendMessageBatchEveryEntryInvalidAnswersWithAllFailedRejected.cs` |
| `sqs.send-message-batch-lowercase-trace-header-key-rejected` | `5861b92` | ported | `Sqs/SendMessageBatchLowercaseTraceHeaderKeyRejected.cs` |
| `sqs.send-message-batch-partial-failure` | `4df2823` | ported | `Sqs/SendMessageBatchPartialFailure.cs` |
| `sqs.send-message-batch-refused-entries-keep-their-ids-and-positions-rejected` | `5861b92` | ported | `Sqs/SendMessageBatchRefusedEntriesKeepTheirIdsAndPositionsRejected.cs` |
| `sqs.send-message-batch-reserved-attribute-name-prefix-fails-alone` | `abd0811` | ported | `Sqs/SendMessageBatchReservedAttributeNamePrefixFailsAlone.cs` |
| `sqs.send-message-batch-too-many-entries-rejected` | `4df2823` | ported | `Sqs/SendMessageBatchTooManyEntriesRejected.cs` |
| `sqs.send-message-batch-total-at-one-mebibyte-accepted-one-byte-over-rejected` | `5861b92` | ported | `Sqs/SendMessageBatchTotalAtOneMebibyteAcceptedOneByteOverRejected.cs` |
| `sqs.send-message-given-the-queue-arn-as-queue-url-rejected` | `763441b` | ported | `Sqs/SendMessageGivenTheQueueArnAsQueueUrlRejected.cs` |
| `sqs.send-message-invalid-body-character-rejected` | `4df2823` | ported | `Sqs/SendMessageInvalidBodyCharacterRejected.cs` |
| `sqs.send-message-list-valued-attribute-rejected` | `8105249` | ported | `Sqs/SendMessageListValuedAttributeRejected.cs` |
| `sqs.send-message-malformed-awstraceheader-accepted-then-dropped` | `4df2823` | ported | `Sqs/SendMessageMalformedAwstraceheaderAcceptedThenDropped.cs` |
| `sqs.send-message-system-attribute-name-in-wrong-case-rejected` | `5861b92` | ported | `Sqs/SendMessageSystemAttributeNameInWrongCaseRejected.cs` |
| `sqs.send-message-under-sign-verify-kms-key-rejected` | `8105249` | not ported | KMS keys |
| `sqs.send-outside-the-vpc-endpoint-a-queue-policy-requires-rejected` | `8105249` | known gap: SourceVpce | `Sqs/SendOutsideTheVpcEndpointAQueuePolicyRequiresRejected.cs` |
| `sqs.send-receive-delete-lifecycle` | `4df2823` | ported | `Sqs/SendReceiveDeleteLifecycle.cs` |
| `sqs.sender-id-and-sent-timestamp-derive-from-the-caller-and-the-live-clock` | `4df2823` | ported | `Sqs/SenderIdAndSentTimestampDeriveFromTheCallerAndTheLiveClock.cs` |
| `sqs.server-side-message-retention-auto-expunge` | `4df2823` | ported | `Sqs/ServerSideMessageRetentionAutoExpunge.cs` |
| `sqs.server-side-sse-kms-transparent-round-trip` | `4df2823` | not ported | KMS keys |
| `sqs.set-queue-attributes-invalid-attribute-name` | `4df2823` | ported | `Sqs/SetQueueAttributesInvalidAttributeName.cs` |
| `sqs.set-queue-attributes-invalid-policy-json-rejected` | `4df2823` | ported | `Sqs/SetQueueAttributesInvalidPolicyJsonRejected.cs` |
| `sqs.set-queue-attributes-one-invalid-value-applies-none-rejected` | `4df2823` | ported | `Sqs/SetQueueAttributesOneInvalidValueAppliesNoneRejected.cs` |
| `sqs.set-queue-attributes-policy-over-twenty-statements-rejected` | `5861b92` | ported | `Sqs/SetQueueAttributesPolicyOverTwentyStatementsRejected.cs` |
| `sqs.set-queue-attributes-policy-statement-limits-rejected` | `4df2823` | ported | `Sqs/SetQueueAttributesPolicyStatementLimitsRejected.cs` |
| `sqs.set-queue-attributes-propagates-to-get-queue-attributes` | `4df2823` | ported | `Sqs/SetQueueAttributesPropagatesToGetQueueAttributes.cs` |
| `sqs.set-queue-attributes-readonly-attribute-rejected` | `4df2823` | ported | `Sqs/SetQueueAttributesReadonlyAttributeRejected.cs` |
| `sqs.set-queue-attributes-redrive-policy-with-an-unknown-key-rejected` | `8105249` | ported | `Sqs/SetQueueAttributesRedrivePolicyWithAnUnknownKeyRejected.cs` |
| `sqs.set-queue-attributes-roundtrip` | `4df2823` | ported | `Sqs/SetQueueAttributesRoundtrip.cs` |
| `sqs.shared-dead-letter-queue-redrive-returns-each-message-to-its-own-source` | `f50b34c` | ported | `Sqs/SharedDeadLetterQueueRedriveReturnsEachMessageToItsOwnSource.cs` |
| `sqs.short-poll-receives-keep-returning-until-every-message-is-drained` | `763441b` | ported | `Sqs/ShortPollReceivesKeepReturningUntilEveryMessageIsDrained.cs` |
| `sqs.short-poll-repeated-receives-drain-every-message-of-a-small-queue` | `763441b` | ported | `Sqs/ShortPollRepeatedReceivesDrainEveryMessageOfASmallQueue.cs` |
| `sqs.short-poll-repeated-receives-return-every-message` | `763441b` | ported | `Sqs/ShortPollRepeatedReceivesReturnEveryMessage.cs` |
| `sqs.short-poll-returns-immediately` | `4df2823` | ported | `Sqs/ShortPollReturnsImmediately.cs` |
| `sqs.short-poll-returns-no-message-while-every-message-is-in-flight-or-delayed` | `763441b` | ported | `Sqs/ShortPollReturnsNoMessageWhileEveryMessageIsInFlightOrDelayed.cs` |
| `sqs.short-poll-returns-nothing-while-every-message-is-in-flight-or-delayed` | `763441b` | ported | `Sqs/ShortPollReturnsNothingWhileEveryMessageIsInFlightOrDelayed.cs` |
| `sqs.short-polls-drain-every-message-of-a-small-standard-queue` | `763441b` | ported | `Sqs/ShortPollsDrainEveryMessageOfASmallStandardQueue.cs` |
| `sqs.single-message-operations-on-a-deleted-queue-rejected` | `abd0811` | ported | `Sqs/SingleMessageOperationsOnADeletedQueueRejected.cs` |
| `sqs.sqsbatch-delete-duplicate-receipt-handle-deleted-once` | `4df2823` | ported | `Sqs/SqsbatchDeleteDuplicateReceiptHandleDeletedOnce.cs` |
| `sqs.sqsbatch-delete-full-width-one-bogus-handle-rejected` | `4df2823` | ported | `Sqs/SqsbatchDeleteFullWidthOneBogusHandleRejected.cs` |
| `sqs.sqsbatch-fifo-send-one-invalid-entry-rejects-whole-batch` | `4df2823` | ported | `Sqs/SqsbatchFifoSendOneInvalidEntryRejectsWholeBatch.cs` |
| `sqs.sqsbatch-send-full-width-one-invalid-entry-rejected` | `4df2823` | ported | `Sqs/SqsbatchSendFullWidthOneInvalidEntryRejected.cs` |
| `sqs.sqsbatch-send-partial-failure-preserves-survivor-attributes` | `4df2823` | ported | `Sqs/SqsbatchSendPartialFailurePreservesSurvivorAttributes.cs` |
| `sqs.sqsbatch-send-request-level-error-preempts-entry-failures-rejected` | `4df2823` | ported | `Sqs/SqsbatchSendRequestLevelErrorPreemptsEntryFailuresRejected.cs` |
| `sqs.sse-kms-consumer-without-decrypt-drives-message-to-dlq` | `4df2823` | not ported | KMS keys |
| `sqs.sse-kms-invalid-key-rejected` | `4df2823` | ported | `Sqs/SseKmsInvalidKeyRejected.cs` |
| `sqs.sse-kms-producer-needs-generate-data-key-on-a-customer-key` | `4df2823` | not ported | KMS keys |
| `sqs.sse-rejects-anonymous-sendmessage-that-an-unencrypted-queue-accepts` | `4df2823` | ported | `Sqs/SseRejectsAnonymousSendmessageThatAnUnencryptedQueueAccepts.cs` |
| `sqs.sse-sqs-is-the-default-and-exclusive-with-sse-kms` | `4df2823` | not ported | KMS keys |
| `sqs.sse-sqs-managed-encryption-round-trips-body-byte-exact` | `4df2823` | ported | `Sqs/SseSqsManagedEncryptionRoundTripsBodyByteExact.cs` |
| `sqs.standard-queue-batch-entry-deduplication-id-rejected` | `763441b` | ported | `Sqs/StandardQueueBatchEntryDeduplicationIdRejected.cs` |
| `sqs.standard-queue-batch-entry-group-id-over-128-characters-rejected` | `763441b` | ported | `Sqs/StandardQueueBatchEntryGroupIdOver128CharactersRejected.cs` |
| `sqs.standard-queue-batch-entry-malformed-group-id-rejected` | `763441b` | ported | `Sqs/StandardQueueBatchEntryMalformedGroupIdRejected.cs` |
| `sqs.standard-queue-batch-entry-with-deduplication-id-fails-alone-rejected` | `763441b` | ported | `Sqs/StandardQueueBatchEntryWithDeduplicationIdFailsAloneRejected.cs` |
| `sqs.standard-queue-batch-entry-with-deduplication-id-rejected` | `763441b` | ported | `Sqs/StandardQueueBatchEntryWithDeduplicationIdRejected.cs` |
| `sqs.standard-queue-batch-message-group-id-over-128-characters-fails-alone-rejected` | `763441b` | ported | `Sqs/StandardQueueBatchMessageGroupIdOver128CharactersFailsAloneRejected.cs` |
| `sqs.standard-queue-concurrent-producers-and-consumers-lose-no-message` | `4df2823` | ported | `Sqs/StandardQueueConcurrentProducersAndConsumersLoseNoMessage.cs` |
| `sqs.standard-queue-holds-more-than-one-thousand-messages` | `4df2823` | ported | `Sqs/StandardQueueHoldsMoreThanOneThousandMessages.cs` |
| `sqs.standard-queue-ignores-a-reused-receive-request-attempt-id` | `763441b` | ported | `Sqs/StandardQueueIgnoresAReusedReceiveRequestAttemptId.cs` |
| `sqs.standard-queue-ignores-the-receive-attempt-id-a-fifo-queue-replays` | `763441b` | ported | `Sqs/StandardQueueIgnoresTheReceiveAttemptIdAFifoQueueReplays.cs` |
| `sqs.standard-queue-lost-receive-stays-in-flight-until-visibility-expires` | `763441b` | ported | `Sqs/StandardQueueLostReceiveStaysInFlightUntilVisibilityExpires.cs` |
| `sqs.standard-queue-message-deduplication-id-rejected` | `4df2823` | ported | `Sqs/StandardQueueMessageDeduplicationIdRejected.cs` |
| `sqs.standard-queue-message-group-id-is-surfaced-and-never-locks-the-group` | `4df2823` | ported | `Sqs/StandardQueueMessageGroupIdIsSurfacedAndNeverLocksTheGroup.cs` |
| `sqs.standard-queue-message-group-id-validated` | `4df2823` | ported | `Sqs/StandardQueueMessageGroupIdValidated.cs` |
| `sqs.start-message-move-task-destination-arn-to-third-queue-bypasses-original-source` | `4df2823` | ported | `Sqs/StartMessageMoveTaskDestinationArnToThirdQueueBypassesOriginalSource.cs` |
| `sqs.start-message-move-task-invalid-rate-rejected` | `4df2823` | ported | `Sqs/StartMessageMoveTaskInvalidRateRejected.cs` |
| `sqs.start-message-move-task-on-directly-sent-message-fails-could-not-determine-source` | `4df2823` | ported | `Sqs/StartMessageMoveTaskOnDirectlySentMessageFailsCouldNotDetermineSource.cs` |
| `sqs.start-message-move-task-self-referential-destination-rejected` | `4df2823` | ported | `Sqs/StartMessageMoveTaskSelfReferentialDestinationRejected.cs` |
| `sqs.start-message-move-task-type-mismatch-rejected` | `4df2823` | ported | `Sqs/StartMessageMoveTaskTypeMismatchRejected.cs` |
| `sqs.start-message-move-task-while-one-running-rejected` | `4df2823` | ported | `Sqs/StartMessageMoveTaskWhileOneRunningRejected.cs` |
| `sqs.string-attribute-value-outside-the-xml-character-set-rejected` | `f50b34c` | ported | `Sqs/StringAttributeValueOutsideTheXmlCharacterSetRejected.cs` |
| `sqs.string-attribute-value-with-a-disallowed-character-rejected` | `f50b34c` | ported | `Sqs/StringAttributeValueWithADisallowedCharacterRejected.cs` |
| `sqs.tag-calls-resolve-a-bare-queue-name-given-as-queue-url` | `763441b` | ported | `Sqs/TagCallsResolveABareQueueNameGivenAsQueueUrl.cs` |
| `sqs.tag-keys-differing-only-in-case-are-distinct-tags` | `763441b` | ported | `Sqs/TagKeysDifferingOnlyInCaseAreDistinctTags.cs` |
| `sqs.tag-nonexistent-queue` | `4df2823` | ported | `Sqs/TagNonexistentQueue.cs` |
| `sqs.tag-operations-on-a-deleted-queue-rejected` | `4df2823` | ported | `Sqs/TagOperationsOnADeletedQueueRejected.cs` |
| `sqs.tag-queue-invalid-tag-key-rejected` | `4df2823` | ported | `Sqs/TagQueueInvalidTagKeyRejected.cs` |
| `sqs.tag-queue-merge-preserves-existing-tags` | `4df2823` | ported | `Sqs/TagQueueMergePreservesExistingTags.cs` |
| `sqs.tag-queue-over-fifty-tags-rejected` | `4df2823` | ported | `Sqs/TagQueueOverFiftyTagsRejected.cs` |
| `sqs.tag-queue-roundtrip` | `4df2823` | ported | `Sqs/TagQueueRoundtrip.cs` |
| `sqs.tag-queue-system-prefix-and-length-boundaries-rejected` | `4df2823` | ported | `Sqs/TagQueueSystemPrefixAndLengthBoundariesRejected.cs` |
| `sqs.trace-header-not-counted-toward-ten-message-attributes-rejected` | `5861b92` | ported | `Sqs/TraceHeaderNotCountedTowardTenMessageAttributesRejected.cs` |
| `sqs.trace-header-typed-other-than-string-is-digested-but-not-delivered` | `763441b` | ported | `Sqs/TraceHeaderTypedOtherThanStringIsDigestedButNotDelivered.cs` |
| `sqs.trace-header-value-outside-the-xml-character-set-rejected` | `f50b34c` | ported | `Sqs/TraceHeaderValueOutsideTheXmlCharacterSetRejected.cs` |
| `sqs.trace-header-with-a-list-or-second-value-field-rejected` | `8105249` | ported | `Sqs/TraceHeaderWithAListOrSecondValueFieldRejected.cs` |
| `sqs.trace-id-request-header-becomes-aws-trace-header-attribute` | `f50b34c` | ported | `Sqs/TraceIdRequestHeaderBecomesAwsTraceHeaderAttribute.cs` |
| `sqs.untag-queue-after-retagging-a-present-key-removes-the-key` | `abd0811` | ported | `Sqs/UntagQueueAfterRetaggingAPresentKeyRemovesTheKey.cs` |
| `sqs.untag-queue-of-fresh-keys-restores-the-tags-listed-before` | `abd0811` | ported | `Sqs/UntagQueueOfFreshKeysRestoresTheTagsListedBefore.cs` |
| `sqs.visibility-extension-capped-at-twelve-hours-from-receive-rejected` | `4df2823` | ported | `Sqs/VisibilityExtensionCappedAtTwelveHoursFromReceiveRejected.cs` |
| `sqs.visibility-heartbeat-hides-a-message-from-concurrent-pollers` | `4df2823` | ported | `Sqs/VisibilityHeartbeatHidesAMessageFromConcurrentPollers.cs` |
| `sqs.visibility-release-of-a-purged-message-is-accepted-and-delivers-nothing` | `8105249` | ported | `Sqs/VisibilityReleaseOfAPurgedMessageIsAcceptedAndDeliversNothing.cs` |
| `sqs.visibility-timeout-natural-expiry` | `4df2823` | ported | `Sqs/VisibilityTimeoutNaturalExpiry.cs` |
| `sqs.visibility-timeout-out-of-range-rejected` | `4df2823` | ported | `Sqs/VisibilityTimeoutOutOfRangeRejected.cs` |
| `sqs.visibility-timeout-shorten-and-receive-override` | `4df2823` | ported | `Sqs/VisibilityTimeoutShortenAndReceiveOverride.cs` |
| `sqs.wildcard-attribute-filter-subset-digest-contrasts-full-digest` | `abd0811` | ported | `Sqs/WildcardAttributeFilterSubsetDigestContrastsFullDigest.cs` |
| `sqs.woken-long-poll-returns-at-most-its-maximum-and-leaves-the-rest` | `763441b` | ported | `Sqs/WokenLongPollReturnsAtMostItsMaximumAndLeavesTheRest.cs` |

## behavioral/s3

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `s3.50-bucket-fanout-object-isolation-and-negative-space` | `4df2823` | ported | `S3/Check50BucketFanoutObjectIsolationAndNegativeSpace.cs` |
| `s3.abac-policy-enforcement` | `4df2823` | ported | `S3/AbacPolicyEnforcement.cs` |
| `s3.abort-multipart-nosuchupload-after-complete` | `4df2823` | ported | `S3/AbortMultipartNosuchuploadAfterComplete.cs` |
| `s3.abort-multipart-upload-empty-key-rejected` | `5861b92` | ported | `S3/AbortMultipartUploadEmptyKeyRejected.cs` |
| `s3.abort-multipart-upload-initiated-time-mismatch-rejected` | `5861b92` | ported | `S3/AbortMultipartUploadInitiatedTimeMismatchRejected.cs` |
| `s3.access-log-target-grant-malformed-canonical-id-rejected` | `5861b92` | ported | `S3/AccessLogTargetGrantMalformedCanonicalIdRejected.cs` |
| `s3.access-log-target-grant-unknown-group-uri-rejected` | `5861b92` | ported | `S3/AccessLogTargetGrantUnknownGroupUriRejected.cs` |
| `s3.access-log-target-grants-by-canonical-id-and-group-uri-round-trip` | `5861b92` | ported | `S3/AccessLogTargetGrantsByCanonicalIdAndGroupUriRoundTrip.cs` |
| `s3.access-point-arn-copy-source-and-batch-delete-reach-the-bucket` | `5861b92` | not ported | S3 Control access points |
| `s3.access-point-arn-delete-bucket-rejected` | `5861b92` | not ported | S3 Control access points |
| `s3.account-regional-bucket-name-naming-another-region-rejected` | `8105249` | ported | `S3/AccountRegionalBucketNameNamingAnotherRegionRejected.cs` |
| `s3.account-regional-bucket-name-of-64-characters-rejected` | `8105249` | ported | `S3/AccountRegionalBucketNameOf64CharactersRejected.cs` |
| `s3.account-regional-bucket-recreate-rejected-already-owned-and-objects-kept` | `8105249` | ported | `S3/AccountRegionalBucketRecreateRejectedAlreadyOwnedAndObjectsKept.cs` |
| `s3.account-regional-namespace-on-a-name-without-the-suffix-rejected` | `8105249` | ported | `S3/AccountRegionalNamespaceOnANameWithoutTheSuffixRejected.cs` |
| `s3.acl-disabled-bucket-rejects-put-object-acl` | `4df2823` | ported | `S3/AclDisabledBucketRejectsPutObjectAcl.cs` |
| `s3.annotation-crc32-checksum-algorithm-is-stored-and-replaced-on-rewrite` | `5861b92` | ported | `S3/AnnotationCrc32ChecksumAlgorithmIsStoredAndReplacedOnRewrite.cs` |
| `s3.annotation-crc32c-algorithm-digest-follows-an-overwritten-payload` | `5861b92` | ported | `S3/AnnotationCrc32cAlgorithmDigestFollowsAnOverwrittenPayload.cs` |
| `s3.annotation-crc64nvme-checksum-is-stored-and-returned-per-payload` | `5861b92` | ported | `S3/AnnotationCrc64nvmeChecksumIsStoredAndReturnedPerPayload.cs` |
| `s3.annotation-delete-by-invalid-character-name-rejected` | `5861b92` | ported | `S3/AnnotationDeleteByInvalidCharacterNameRejected.cs` |
| `s3.annotation-follows-its-object-under-a-bucket-key-kms-default` | `5861b92` | not ported | KMS keys |
| `s3.annotation-get-and-delete-with-empty-name-rejected` | `5861b92` | ported | `S3/AnnotationGetAndDeleteWithEmptyNameRejected.cs` |
| `s3.annotation-if-match-on-a-noncurrent-version-rejected-for-the-latest-etag` | `5861b92` | ported | `S3/AnnotationIfMatchOnANoncurrentVersionRejectedForTheLatestEtag.cs` |
| `s3.annotation-list-entry-agrees-with-get-annotation` | `5861b92` | ported | `S3/AnnotationListEntryAgreesWithGetAnnotation.cs` |
| `s3.annotation-md5-checksum-algorithm-is-stored-and-returned` | `f50b34c` | ported | `S3/AnnotationMd5ChecksumAlgorithmIsStoredAndReturned.cs` |
| `s3.annotation-name-validation-rejected` | `4df2823` | ported | `S3/AnnotationNameValidationRejected.cs` |
| `s3.annotation-name-with-non-decimal-number-rejected` | `5861b92` | ported | `S3/AnnotationNameWithNonDecimalNumberRejected.cs` |
| `s3.annotation-names-reserved-prefix-any-case-and-byte-length-rejected` | `5861b92` | ported | `S3/AnnotationNamesReservedPrefixAnyCaseAndByteLengthRejected.cs` |
| `s3.annotation-object-if-match-requires-the-current-etag` | `abd0811` | ported | `S3/AnnotationObjectIfMatchRequiresTheCurrentEtag.cs` |
| `s3.annotation-on-a-key-with-only-an-open-multipart-upload-rejected` | `5861b92` | ported | `S3/AnnotationOnAKeyWithOnlyAnOpenMultipartUploadRejected.cs` |
| `s3.annotation-on-sse-c-object-rejected` | `5861b92` | ported | `S3/AnnotationOnSseCObjectRejected.cs` |
| `s3.annotation-payload-checksums-echo-on-get-with-checksum-mode` | `5861b92` | ported | `S3/AnnotationPayloadChecksumsEchoOnGetWithChecksumMode.cs` |
| `s3.annotation-put-refuses-names-holding-a-space-slash-or-symbol` | `f50b34c` | ported | `S3/AnnotationPutRefusesNamesHoldingASpaceSlashOrSymbol.cs` |
| `s3.annotation-put-rejected-for-a-mismatched-sha256` | `5861b92` | ported | `S3/AnnotationPutRejectedForAMismatchedSha256.cs` |
| `s3.annotation-put-rejected-for-a-payload-that-is-not-utf8` | `5861b92` | ported | `S3/AnnotationPutRejectedForAPayloadThatIsNotUtf8.cs` |
| `s3.annotation-put-rejected-for-two-checksum-headers` | `5861b92` | ported | `S3/AnnotationPutRejectedForTwoChecksumHeaders.cs` |
| `s3.annotation-put-with-a-wrong-xxhash3-digest-rejected-then-the-right-one-returned` | `f50b34c` | ported | `S3/AnnotationPutWithAWrongXxhash3DigestRejectedThenTheRightOneReturned.cs` |
| `s3.annotation-put-with-a-wrong-xxhash64-rejected` | `5861b92` | ported | `S3/AnnotationPutWithAWrongXxhash64Rejected.cs` |
| `s3.annotation-read-checksum-mode-outside-enabled-rejected` | `5861b92` | ported | `S3/AnnotationReadChecksumModeOutsideEnabledRejected.cs` |
| `s3.annotation-reports-the-encryption-of-its-parent-object` | `5861b92` | ported | `S3/AnnotationReportsTheEncryptionOfItsParentObject.cs` |
| `s3.annotation-rewrite-with-a-mismatched-crc64nvme-rejected` | `5861b92` | ported | `S3/AnnotationRewriteWithAMismatchedCrc64nvmeRejected.cs` |
| `s3.annotation-rewrite-with-a-wrong-md5-checksum-rejected-and-the-prior-payload-kept` | `f50b34c` | ported | `S3/AnnotationRewriteWithAWrongMd5ChecksumRejectedAndThePriorPayloadKept.cs` |
| `s3.annotation-sha1-algorithm-digest-leaves-the-object-checksum-unchanged` | `5861b92` | ported | `S3/AnnotationSha1AlgorithmDigestLeavesTheObjectChecksumUnchanged.cs` |
| `s3.annotation-sha512-algorithm-digest-covers-a-payload-at-the-one-mib-maximum` | `5861b92` | ported | `S3/AnnotationSha512AlgorithmDigestCoversAPayloadAtTheOneMibMaximum.cs` |
| `s3.annotation-stale-if-match-rejected-before-the-annotation-name-is-resolved` | `5861b92` | ported | `S3/AnnotationStaleIfMatchRejectedBeforeTheAnnotationNameIsResolved.cs` |
| `s3.annotation-stays-scoped-to-its-version-across-get-list-delete` | `abd0811` | ported | `S3/AnnotationStaysScopedToItsVersionAcrossGetListDelete.cs` |
| `s3.annotation-table-disable-with-encryption-rejected` | `5861b92` | ported | `S3/AnnotationTableDisableWithEncryptionRejected.cs` |
| `s3.annotation-table-enable-while-enabled-keeps-its-table` | `f50b34c` | not ported | S3 Tables |
| `s3.annotation-table-update-with-no-state-rejected` | `8105249` | ported | `S3/AnnotationTableUpdateWithNoStateRejected.cs` |
| `s3.annotation-with-a-crc32-of-other-bytes-rejected` | `f50b34c` | ported | `S3/AnnotationWithACrc32OfOtherBytesRejected.cs` |
| `s3.annotation-writes-keep-the-object-etag-so-one-if-match-guards-each-write` | `5861b92` | ported | `S3/AnnotationWritesKeepTheObjectEtagSoOneIfMatchGuardsEachWrite.cs` |
| `s3.annotation-writes-on-a-governance-retained-version-rejected` | `f50b34c` | ported | `S3/AnnotationWritesOnAGovernanceRetainedVersionRejected.cs` |
| `s3.annotation-xxhash128-digest-is-stored-then-follows-a-rewrite-to-xxhash3` | `5861b92` | ported | `S3/AnnotationXxhash128DigestIsStoredThenFollowsARewriteToXxhash3.cs` |
| `s3.annotations-on-an-archived-object-need-no-restore` | `8105249` | ported | `S3/AnnotationsOnAnArchivedObjectNeedNoRestore.cs` |
| `s3.append-offset-zero-creates-a-missing-object-and-is-refused-once-it-exists` | `8105249` | ported | `S3/AppendOffsetZeroCreatesAMissingObjectAndIsRefusedOnceItExists.cs` |
| `s3.append-to-multipart-object-at-first-part-end-rejected` | `8105249` | ported | `S3/AppendToMultipartObjectAtFirstPartEndRejected.cs` |
| `s3.asymmetric-key-bucket-default-copy-object-rejected` | `5861b92` | not ported | KMS keys |
| `s3.asymmetric-key-bucket-default-create-multipart-upload-rejected` | `5861b92` | not ported | KMS keys |
| `s3.asymmetric-key-bucket-default-put-object-rejected` | `5861b92` | not ported | KMS keys |
| `s3.aws-cli-lists-the-same-subdirectories-as-the-sdk` | `5861b92` | ported | `S3/AwsCliListsTheSameSubdirectoriesAsTheSdk.cs` |
| `s3.batch-delete-under-if-match-policy-denies-only-unconditional-entries` | `8105249` | ported | `S3/BatchDeleteUnderIfMatchPolicyDeniesOnlyUnconditionalEntries.cs` |
| `s3.block-public-acls-rejects-a-public-read-create-multipart-upload` | `5861b92` | ported | `S3/BlockPublicAclsRejectsAPublicReadCreateMultipartUpload.cs` |
| `s3.block-public-acls-rejects-an-all-users-grant-header-on-put-object` | `f50b34c` | ported | `S3/BlockPublicAclsRejectsAnAllUsersGrantHeaderOnPutObject.cs` |
| `s3.block-public-policy-public-grant-rejected-oac-scoped-grant-accepted` | `5861b92` | ported | `S3/BlockPublicPolicyPublicGrantRejectedOacScopedGrantAccepted.cs` |
| `s3.block-public-policy-verdict-on-userid-ifexists-and-forallvalues-conditions` | `5861b92` | ported | `S3/BlockPublicPolicyVerdictOnUseridIfexistsAndForallvaluesConditions.cs` |
| `s3.browser-form-post-sent-url-encoded-rejected` | `5861b92` | ported | `S3/BrowserFormPostSentUrlEncodedRejected.cs` |
| `s3.bucket-abac-invalid-status-rejected` | `4df2823` | ported | `S3/BucketAbacInvalidStatusRejected.cs` |
| `s3.bucket-abac-lowercase-status-rejected` | `5861b92` | ported | `S3/BucketAbacLowercaseStatusRejected.cs` |
| `s3.bucket-abac-roundtrip` | `4df2823` | ported | `S3/BucketAbacRoundtrip.cs` |
| `s3.bucket-accelerate-configuration-roundtrip` | `4df2823` | ported | `S3/BucketAccelerateConfigurationRoundtrip.cs` |
| `s3.bucket-acl-conflicting-grants-rejected` | `4df2823` | ported | `S3/BucketAclConflictingGrantsRejected.cs` |
| `s3.bucket-acl-owner-full-control-default` | `4df2823` | ported | `S3/BucketAclOwnerFullControlDefault.cs` |
| `s3.bucket-acl-public-grant-blocked-by-public-access-block-rejected` | `4df2823` | ported | `S3/BucketAclPublicGrantBlockedByPublicAccessBlockRejected.cs` |
| `s3.bucket-acl-put-get-roundtrip` | `4df2823` | ported | `S3/BucketAclPutGetRoundtrip.cs` |
| `s3.bucket-acl-roundtrip` | `4df2823` | ported | `S3/BucketAclRoundtrip.cs` |
| `s3.bucket-acl-with-101-grants-rejected-and-100-kept` | `5861b92` | ported | `S3/BucketAclWith101GrantsRejectedAnd100Kept.cs` |
| `s3.bucket-acl-write-blocked-by-ownership-enforced` | `4df2823` | ported | `S3/BucketAclWriteBlockedByOwnershipEnforced.cs` |
| `s3.bucket-analytics-configuration-lifecycle` | `4df2823` | ported | `S3/BucketAnalyticsConfigurationLifecycle.cs` |
| `s3.bucket-analytics-configuration-roundtrip` | `4df2823` | ported | `S3/BucketAnalyticsConfigurationRoundtrip.cs` |
| `s3.bucket-create-delete` | `4df2823` | ported | `S3/BucketCreateDelete.cs` |
| `s3.bucket-created-without-access-settings-is-private-to-its-owner` | `5861b92` | ported | `S3/BucketCreatedWithoutAccessSettingsIsPrivateToItsOwner.cs` |
| `s3.bucket-default-event-hold-places-new-objects-under-hold` | `5861b92` | ported | `S3/BucketDefaultEventHoldPlacesNewObjectsUnderHold.cs` |
| `s3.bucket-default-retention-derives-the-retain-until-date-and-blocks-the-delete` | `4df2823` | ported | `S3/BucketDefaultRetentionDerivesTheRetainUntilDateAndBlocksTheDelete.cs` |
| `s3.bucket-default-storage-class-configuration-without-a-class-rejected` | `f50b34c` | ported | `S3/BucketDefaultStorageClassConfigurationWithoutAClassRejected.cs` |
| `s3.bucket-default-storage-class-lands-on-new-versions-only` | `8105249` | ported | `S3/BucketDefaultStorageClassLandsOnNewVersionsOnly.cs` |
| `s3.bucket-default-storage-class-lowercase-value-rejected` | `f50b34c` | ported | `S3/BucketDefaultStorageClassLowercaseValueRejected.cs` |
| `s3.bucket-default-storage-class-reads-back-and-steers-later-writes` | `f50b34c` | ported | `S3/BucketDefaultStorageClassReadsBackAndSteersLaterWrites.cs` |
| `s3.bucket-default-storage-class-refuses-standard-ia-and-keeps-stored-class` | `f50b34c` | ported | `S3/BucketDefaultStorageClassRefusesStandardIaAndKeepsStoredClass.cs` |
| `s3.bucket-encryption-config-lifecycle` | `4df2823` | ported | `S3/BucketEncryptionConfigLifecycle.cs` |
| `s3.bucket-encryption-lifecycle` | `4df2823` | ported | `S3/BucketEncryptionLifecycle.cs` |
| `s3.bucket-holding-more-than-sixty-four-mib-reads-back-every-object` | `4df2823` | ported | `S3/BucketHoldingMoreThanSixtyFourMibReadsBackEveryObject.cs` |
| `s3.bucket-intelligent-tiering-archive-tier-minimum-days-rejected` | `4df2823` | ported | `S3/BucketIntelligentTieringArchiveTierMinimumDaysRejected.cs` |
| `s3.bucket-intelligent-tiering-configuration-lifecycle` | `4df2823` | ported | `S3/BucketIntelligentTieringConfigurationLifecycle.cs` |
| `s3.bucket-intelligent-tiering-filtered-configs-replace-not-duplicate` | `4df2823` | ported | `S3/BucketIntelligentTieringFilteredConfigsReplaceNotDuplicate.cs` |
| `s3.bucket-intelligent-tiering-roundtrip` | `4df2823` | ported | `S3/BucketIntelligentTieringRoundtrip.cs` |
| `s3.bucket-inventory-configuration-lifecycle` | `4df2823` | ported | `S3/BucketInventoryConfigurationLifecycle.cs` |
| `s3.bucket-inventory-configuration-roundtrip` | `4df2823` | ported | `S3/BucketInventoryConfigurationRoundtrip.cs` |
| `s3.bucket-logging-config-roundtrip` | `4df2823` | ported | `S3/BucketLoggingConfigRoundtrip.cs` |
| `s3.bucket-logging-roundtrip` | `4df2823` | ported | `S3/BucketLoggingRoundtrip.cs` |
| `s3.bucket-metadata-annotation-table-update` | `4df2823` | ported | `S3/BucketMetadataAnnotationTableUpdate.cs` |
| `s3.bucket-metadata-configuration-duplicate-create-rejected` | `4df2823` | ported | `S3/BucketMetadataConfigurationDuplicateCreateRejected.cs` |
| `s3.bucket-metadata-configuration-lifecycle` | `4df2823` | ported | `S3/BucketMetadataConfigurationLifecycle.cs` |
| `s3.bucket-metadata-configuration-roundtrip` | `4df2823` | ported | `S3/BucketMetadataConfigurationRoundtrip.cs` |
| `s3.bucket-metadata-inventory-table-update` | `4df2823` | ported | `S3/BucketMetadataInventoryTableUpdate.cs` |
| `s3.bucket-metadata-journal-table-update` | `4df2823` | ported | `S3/BucketMetadataJournalTableUpdate.cs` |
| `s3.bucket-metadata-table-configuration-lifecycle` | `4df2823` | ported | `S3/BucketMetadataTableConfigurationLifecycle.cs` |
| `s3.bucket-metadata-table-update-roundtrip` | `4df2823` | ported | `S3/BucketMetadataTableUpdateRoundtrip.cs` |
| `s3.bucket-metadata-table-updates-refused-while-journal-creating` | `4df2823` | ported | `S3/BucketMetadataTableUpdatesRefusedWhileJournalCreating.cs` |
| `s3.bucket-metadata-table-v1-surface-closed` | `abd0811` | ported | `S3/BucketMetadataTableV1SurfaceClosed.cs` |
| `s3.bucket-metrics-configuration-delete-reflected-in-list-then-get-rejected` | `4df2823` | ported | `S3/BucketMetricsConfigurationDeleteReflectedInListThenGetRejected.cs` |
| `s3.bucket-metrics-configuration-filter-prefix-and-tag-combo` | `4df2823` | ported | `S3/BucketMetricsConfigurationFilterPrefixAndTagCombo.cs` |
| `s3.bucket-metrics-configuration-multi-filter-listing` | `4df2823` | ported | `S3/BucketMetricsConfigurationMultiFilterListing.cs` |
| `s3.bucket-name-of-sixty-four-characters-rejected` | `5861b92` | ported | `S3/BucketNameOfSixtyFourCharactersRejected.cs` |
| `s3.bucket-namespace-condition-key-denied-global-create` | `8105249` | ported | `S3/BucketNamespaceConditionKeyDeniedGlobalCreate.cs` |
| `s3.bucket-owner-preferred-restores-per-version-acls-after-enforcement` | `5861b92` | ported | `S3/BucketOwnerPreferredRestoresPerVersionAclsAfterEnforcement.cs` |
| `s3.bucket-ownership-controls-invalid-value-rejected` | `4df2823` | ported | `S3/BucketOwnershipControlsInvalidValueRejected.cs` |
| `s3.bucket-ownership-controls-lifecycle` | `4df2823` | ported | `S3/BucketOwnershipControlsLifecycle.cs` |
| `s3.bucket-ownership-controls-roundtrip` | `4df2823` | ported | `S3/BucketOwnershipControlsRoundtrip.cs` |
| `s3.bucket-policy-auth-type-condition-presigned-get-rejected` | `8105249` | ported | `S3/BucketPolicyAuthTypeConditionPresignedGetRejected.cs` |
| `s3.bucket-policy-delimiter-condition-listing-rejected` | `8105249` | ported | `S3/BucketPolicyDelimiterConditionListingRejected.cs` |
| `s3.bucket-policy-deny-enforcement` | `4df2823` | ported | `S3/BucketPolicyDenyEnforcement.cs` |
| `s3.bucket-policy-deny-on-resource-tag-rejects-reads-from-the-frozen-bucket-only` | `8105249` | ported | `S3/BucketPolicyDenyOnResourceTagRejectsReadsFromTheFrozenBucketOnly.cs` |
| `s3.bucket-policy-metadata-directive-condition-replace-copy-rejected` | `8105249` | ported | `S3/BucketPolicyMetadataDirectiveConditionReplaceCopyRejected.cs` |
| `s3.bucket-policy-over-twenty-kb-rejected` | `abd0811` | ported | `S3/BucketPolicyOverTwentyKbRejected.cs` |
| `s3.bucket-policy-prefix-condition-listing-denied` | `5861b92` | ported | `S3/BucketPolicyPrefixConditionListingDenied.cs` |
| `s3.bucket-policy-request-object-tag-keys-unlisted-key-rejected` | `8105249` | ported | `S3/BucketPolicyRequestObjectTagKeysUnlistedKeyRejected.cs` |
| `s3.bucket-policy-resource-tag-deny-put-object-denied-once-abac-is-enabled` | `8105249` | ported | `S3/BucketPolicyResourceTagDenyPutObjectDeniedOnceAbacIsEnabled.cs` |
| `s3.bucket-policy-roundtrip` | `4df2823` | ported | `S3/BucketPolicyRoundtrip.cs` |
| `s3.bucket-policy-size-limit-ignores-whitespace-and-rejects-an-oversized-document` | `5861b92` | ported | `S3/BucketPolicySizeLimitIgnoresWhitespaceAndRejectsAnOversizedDocument.cs` |
| `s3.bucket-policy-statement-with-action-and-notaction-rejected-notaction-alone-accepted` | `f50b34c` | ported | `S3/BucketPolicyStatementWithActionAndNotactionRejectedNotactionAloneAccepted.cs` |
| `s3.bucket-policy-status-reflects-policy` | `4df2823` | ported | `S3/BucketPolicyStatusReflectsPolicy.cs` |
| `s3.bucket-policy-storage-class-condition-put-denied` | `8105249` | ported | `S3/BucketPolicyStorageClassConditionPutDenied.cs` |
| `s3.bucket-replication-config-lifecycle` | `4df2823` | ported | `S3/BucketReplicationConfigLifecycle.cs` |
| `s3.bucket-replication-configuration-lifecycle` | `4df2823` | ported | `S3/BucketReplicationConfigurationLifecycle.cs` |
| `s3.bucket-replication-destination-validation-rejected` | `4df2823` | ported | `S3/BucketReplicationDestinationValidationRejected.cs` |
| `s3.bucket-replication-lifecycle` | `4df2823` | ported | `S3/BucketReplicationLifecycle.cs` |
| `s3.bucket-replication-requires-versioning-rejected` | `4df2823` | ported | `S3/BucketReplicationRequiresVersioningRejected.cs` |
| `s3.bucket-replication-roundtrip` | `4df2823` | ported | `S3/BucketReplicationRoundtrip.cs` |
| `s3.bucket-request-payment-invalid-payer-rejected` | `abd0811` | ported | `S3/BucketRequestPaymentInvalidPayerRejected.cs` |
| `s3.bucket-request-payment-not-found-after-delete` | `abd0811` | ported | `S3/BucketRequestPaymentNotFoundAfterDelete.cs` |
| `s3.bucket-request-payment-roundtrip` | `4df2823` | ported | `S3/BucketRequestPaymentRoundtrip.cs` |
| `s3.bucket-resource-tag-grant-ignored-until-abac-is-enabled-rejected` | `8105249` | ported | `S3/BucketResourceTagGrantIgnoredUntilAbacIsEnabledRejected.cs` |
| `s3.bucket-subresource-deletes-leave-bucket-and-objects-intact` | `4df2823` | ported | `S3/BucketSubresourceDeletesLeaveBucketAndObjectsIntact.cs` |
| `s3.bucket-tag-condition-key-admits-reads-only-from-the-matching-tagged-bucket-rejected-elsewhere` | `8105249` | ported | `S3/BucketTagConditionKeyAdmitsReadsOnlyFromTheMatchingTaggedBucketRejectedElsewhere.cs` |
| `s3.bucket-tag-condition-list-on-a-differently-tagged-twin-denied` | `8105249` | ported | `S3/BucketTagConditionListOnADifferentlyTaggedTwinDenied.cs` |
| `s3.bucket-tag-set-shares-one-value-across-keys-but-refuses-a-repeated-key` | `5861b92` | ported | `S3/BucketTagSetSharesOneValueAcrossKeysButRefusesARepeatedKey.cs` |
| `s3.bucket-tagging-over-fifty-rejected` | `abd0811` | ported | `S3/BucketTaggingOverFiftyRejected.cs` |
| `s3.bucket-tagging-reserved-aws-prefix-rejected-and-tag-set-kept` | `5861b92` | ported | `S3/BucketTaggingReservedAwsPrefixRejectedAndTagSetKept.cs` |
| `s3.bucket-tagging-roundtrip` | `4df2823` | ported | `S3/BucketTaggingRoundtrip.cs` |
| `s3.bucket-website-config-lifecycle` | `4df2823` | ported | `S3/BucketWebsiteConfigLifecycle.cs` |
| `s3.bucket-website-configuration-lifecycle` | `4df2823` | ported | `S3/BucketWebsiteConfigurationLifecycle.cs` |
| `s3.bucket-website-roundtrip` | `4df2823` | ported | `S3/BucketWebsiteRoundtrip.cs` |
| `s3.checksum-crc32` | `4df2823` | ported | `S3/ChecksumCrc32.cs` |
| `s3.checksum-sha256` | `4df2823` | ported | `S3/ChecksumSha256.cs` |
| `s3.chunked-put-decoded-length-past-the-streamed-bytes-rejected` | `8105249` | ported | `S3/ChunkedPutDecodedLengthPastTheStreamedBytesRejected.cs` |
| `s3.chunked-put-missing-its-zero-length-final-chunk-rejected` | `8105249` | ported | `S3/ChunkedPutMissingItsZeroLengthFinalChunkRejected.cs` |
| `s3.chunked-put-with-a-truncated-streaming-sentinel-rejected` | `8105249` | ported | `S3/ChunkedPutWithATruncatedStreamingSentinelRejected.cs` |
| `s3.cli-create-sdk-read-s3` | `4df2823` | ported | `S3/CliCreateSdkReadS3.cs` |
| `s3.cli-s3-cp-large-file-multipart-checksum-defaults` | `4df2823` | ported | `S3/CliS3CpLargeFileMultipartChecksumDefaults.cs` |
| `s3.cli-s3-cp-large-file-multipart-etag-shape` | `4df2823` | ported | `S3/CliS3CpLargeFileMultipartEtagShape.cs` |
| `s3.cli-s3-get-nonexistent-key-error` | `4df2823` | ported | `S3/CliS3GetNonexistentKeyError.cs` |
| `s3.cli-s3-put-get-roundtrip` | `4df2823` | ported | `S3/CliS3PutGetRoundtrip.cs` |
| `s3.cli-script-s3-sync-workflow` | `4df2823` | ported | `S3/CliScriptS3SyncWorkflow.cs` |
| `s3.complete-composite-crc32c-upload-citing-a-wrong-part-digest-rejected` | `8105249` | ported | `S3/CompleteCompositeCrc32cUploadCitingAWrongPartDigestRejected.cs` |
| `s3.complete-full-object-crc64nvme-upload-of-copied-parts-with-a-wrong-whole-checksum-rejected` | `8105249` | ported | `S3/CompleteFullObjectCrc64nvmeUploadOfCopiedPartsWithAWrongWholeChecksumRejected.cs` |
| `s3.complete-multipart-empty-part-number-element-rejected` | `8105249` | ported | `S3/CompleteMultipartEmptyPartNumberElementRejected.cs` |
| `s3.complete-multipart-empty-parts-list-rejected` | `5861b92` | ported | `S3/CompleteMultipartEmptyPartsListRejected.cs` |
| `s3.complete-multipart-if-none-match-after-a-mid-upload-delete-marker-conflict-rejected` | `8105249` | ported | `S3/CompleteMultipartIfNoneMatchAfterAMidUploadDeleteMarkerConflictRejected.cs` |
| `s3.complete-multipart-if-none-match-after-deleting-a-never-written-key-conflict-rejected` | `8105249` | ported | `S3/CompleteMultipartIfNoneMatchAfterDeletingANeverWrittenKeyConflictRejected.cs` |
| `s3.complete-multipart-if-none-match-with-an-etag-value-rejected` | `5861b92` | ported | `S3/CompleteMultipartIfNoneMatchWithAnEtagValueRejected.cs` |
| `s3.complete-multipart-listing-a-copied-part-with-a-wrong-crc32c-rejected` | `8105249` | ported | `S3/CompleteMultipartListingACopiedPartWithAWrongCrc32cRejected.cs` |
| `s3.complete-multipart-part-entry-without-etag-rejected` | `5861b92` | ported | `S3/CompleteMultipartPartEntryWithoutEtagRejected.cs` |
| `s3.complete-multipart-part-entry-without-part-number-rejected` | `5861b92` | ported | `S3/CompleteMultipartPartEntryWithoutPartNumberRejected.cs` |
| `s3.complete-multipart-part-subset-discards-the-omitted-part` | `5861b92` | ported | `S3/CompleteMultipartPartSubsetDiscardsTheOmittedPart.cs` |
| `s3.complete-multipart-rejected-for-unknown-part-keeps-the-existing-object` | `5861b92` | ported | `S3/CompleteMultipartRejectedForUnknownPartKeepsTheExistingObject.cs` |
| `s3.complete-multipart-unknown-checksum-type-rejected` | `5861b92` | ported | `S3/CompleteMultipartUnknownChecksumTypeRejected.cs` |
| `s3.complete-multipart-upload-assembles-only-listed-parts-at-their-latest-bytes` | `5861b92` | ported | `S3/CompleteMultipartUploadAssemblesOnlyListedPartsAtTheirLatestBytes.cs` |
| `s3.complete-multipart-upload-copied-part-without-etag-rejected` | `5861b92` | ported | `S3/CompleteMultipartUploadCopiedPartWithoutEtagRejected.cs` |
| `s3.complete-multipart-upload-if-match-after-a-delete-not-found-rejected` | `8105249` | ported | `S3/CompleteMultipartUploadIfMatchAfterADeleteNotFoundRejected.cs` |
| `s3.complete-multipart-upload-if-none-match-after-a-delete-conflicts` | `8105249` | ported | `S3/CompleteMultipartUploadIfNoneMatchAfterADeleteConflicts.cs` |
| `s3.complete-multipart-upload-location-names-the-assembled-object` | `5861b92` | ported | `S3/CompleteMultipartUploadLocationNamesTheAssembledObject.cs` |
| `s3.complete-multipart-upload-mpu-object-size-mismatch-rejected` | `5861b92` | ported | `S3/CompleteMultipartUploadMpuObjectSizeMismatchRejected.cs` |
| `s3.complete-multipart-upload-sha512-undeclared-at-create-rejected` | `5861b92` | ported | `S3/CompleteMultipartUploadSha512UndeclaredAtCreateRejected.cs` |
| `s3.complete-multipart-upload-with-a-mismatched-mpu-object-size-rejected` | `5861b92` | ported | `S3/CompleteMultipartUploadWithAMismatchedMpuObjectSizeRejected.cs` |
| `s3.complete-multipart-upload-with-a-wrong-part-xxhash128-rejected-and-no-object-lands` | `f50b34c` | ported | `S3/CompleteMultipartUploadWithAWrongPartXxhash128RejectedAndNoObjectLands.cs` |
| `s3.complete-multipart-upload-with-an-overwritten-part-etag-rejected` | `5861b92` | ported | `S3/CompleteMultipartUploadWithAnOverwrittenPartEtagRejected.cs` |
| `s3.complete-multipart-with-a-subset-of-parts-assembles-only-the-listed-ones` | `5861b92` | ported | `S3/CompleteMultipartWithASubsetOfPartsAssemblesOnlyTheListedOnes.cs` |
| `s3.complete-multipart-with-a-subset-of-parts-discards-the-unlisted-part` | `5861b92` | ported | `S3/CompleteMultipartWithASubsetOfPartsDiscardsTheUnlistedPart.cs` |
| `s3.complete-multipart-with-an-empty-part-list-rejected` | `5861b92` | ported | `S3/CompleteMultipartWithAnEmptyPartListRejected.cs` |
| `s3.complete-multipart-with-an-mpu-object-size-one-byte-over-rejected` | `5861b92` | ported | `S3/CompleteMultipartWithAnMpuObjectSizeOneByteOverRejected.cs` |
| `s3.complete-multipart-without-a-request-body-rejected` | `5861b92` | ported | `S3/CompleteMultipartWithoutARequestBodyRejected.cs` |
| `s3.complete-xxhash64-upload-citing-the-whole-source-digest-for-a-ranged-copy-rejected` | `8105249` | ported | `S3/CompleteXxhash64UploadCitingTheWholeSourceDigestForARangedCopyRejected.cs` |
| `s3.compliance-default-retention-stores-its-period-in-days-or-years` | `5861b92` | ported | `S3/ComplianceDefaultRetentionStoresItsPeriodInDaysOrYears.cs` |
| `s3.conc-s3-conditional-writes-complete-multipart-if-none-match-rejected-when-key-appears-mid-upload` | `4df2823` | ported | `S3/ConcS3ConditionalWritesCompleteMultipartIfNoneMatchRejectedWhenKeyAppearsMidUpload.cs` |
| `s3.conc-s3-conditional-writes-complete-multipart-stale-if-match-rejected` | `4df2823` | ported | `S3/ConcS3ConditionalWritesCompleteMultipartStaleIfMatchRejected.cs` |
| `s3.conc-s3-conditional-writes-concurrent-multipart-completions-exactly-one-wins` | `4df2823` | ported | `S3/ConcS3ConditionalWritesConcurrentMultipartCompletionsExactlyOneWins.cs` |
| `s3.conc-s3-conditional-writes-get-during-overwrite-returns-a-whole-version` | `4df2823` | ported | `S3/ConcS3ConditionalWritesGetDuringOverwriteReturnsAWholeVersion.cs` |
| `s3.conc-s3-conditional-writes-if-match-on-absent-key-rejected-and-nothing-created` | `4df2823` | ported | `S3/ConcS3ConditionalWritesIfMatchOnAbsentKeyRejectedAndNothingCreated.cs` |
| `s3.conc-s3-conditional-writes-if-match-over-delete-marker-rejected` | `4df2823` | ported | `S3/ConcS3ConditionalWritesIfMatchOverDeleteMarkerRejected.cs` |
| `s3.conc-s3-conditional-writes-lock-stale-holder-release-rejected` | `4df2823` | ported | `S3/ConcS3ConditionalWritesLockStaleHolderReleaseRejected.cs` |
| `s3.conc-s3-conditional-writes-optimistic-counter-loses-no-increment` | `4df2823` | ported | `S3/ConcS3ConditionalWritesOptimisticCounterLosesNoIncrement.cs` |
| `s3.conc-s3-conditional-writes-read-after-conditional-overwrite-every-read-path-is-current` | `4df2823` | ported | `S3/ConcS3ConditionalWritesReadAfterConditionalOverwriteEveryReadPathIsCurrent.cs` |
| `s3.conc-s3-conditional-writes-unconditional-concurrent-puts-leave-exactly-one-whole-body` | `4df2823` | ported | `S3/ConcS3ConditionalWritesUnconditionalConcurrentPutsLeaveExactlyOneWholeBody.cs` |
| `s3.conc-s3-conditional-writes-versioned-noncurrent-etag-if-match-rejected` | `4df2823` | ported | `S3/ConcS3ConditionalWritesVersionedNoncurrentEtagIfMatchRejected.cs` |
| `s3.concurrent-conditional-create-exactly-one-wins` | `4df2823` | ported | `S3/ConcurrentConditionalCreateExactlyOneWins.cs` |
| `s3.concurrent-multipart-completion-race` | `4df2823` | ported | `S3/ConcurrentMultipartCompletionRace.cs` |
| `s3.concurrent-put-if-none-match-exactly-one-wins` | `4df2823` | ported | `S3/ConcurrentPutIfNoneMatchExactlyOneWins.cs` |
| `s3.concurrent-versioned-puts-no-lost-writes` | `4df2823` | ported | `S3/ConcurrentVersionedPutsNoLostWrites.cs` |
| `s3.content-encoding-preserved` | `4df2823` | ported | `S3/ContentEncodingPreserved.cs` |
| `s3.content-type-preserved` | `4df2823` | ported | `S3/ContentTypePreserved.cs` |
| `s3.copy-annotated-object-into-directory-bucket-rejected-unless-excluded` | `5861b92` | ported | `S3/CopyAnnotatedObjectIntoDirectoryBucketRejectedUnlessExcluded.cs` |
| `s3.copy-in-place-without-encryption-headers-takes-the-changed-bucket-default` | `5861b92` | not ported | KMS keys |
| `s3.copy-object-and-ranged-get-return-exact-source-bytes-then-batch-delete-removes-both` | `4df2823` | ported | `S3/CopyObjectAndRangedGetReturnExactSourceBytesThenBatchDeleteRemovesBoth.cs` |
| `s3.copy-object-annotation-exclude-directive-skips-default-copies` | `4df2823` | ported | `S3/CopyObjectAnnotationExcludeDirectiveSkipsDefaultCopies.cs` |
| `s3.copy-object-copy-source-without-key-segment-rejected` | `5861b92` | ported | `S3/CopyObjectCopySourceWithoutKeySegmentRejected.cs` |
| `s3.copy-object-cross-bucket` | `4df2823` | ported | `S3/CopyObjectCrossBucket.cs` |
| `s3.copy-object-customer-key-destination-with-server-side-encryption-header-rejected` | `5861b92` | ported | `S3/CopyObjectCustomerKeyDestinationWithServerSideEncryptionHeaderRejected.cs` |
| `s3.copy-object-defaults-to-the-composite-sources-sha256-as-a-full-object-digest` | `abd0811` | ported | `S3/CopyObjectDefaultsToTheCompositeSourcesSha256AsAFullObjectDigest.cs` |
| `s3.copy-object-foreign-expected-source-bucket-owner-rejected` | `5861b92` | ported | `S3/CopyObjectForeignExpectedSourceBucketOwnerRejected.cs` |
| `s3.copy-object-foreign-expected-source-owner-rejected` | `5861b92` | ported | `S3/CopyObjectForeignExpectedSourceOwnerRejected.cs` |
| `s3.copy-object-from-a-noncurrent-version-carries-that-versions-annotations` | `5861b92` | ported | `S3/CopyObjectFromANoncurrentVersionCarriesThatVersionsAnnotations.cs` |
| `s3.copy-object-from-specific-version-source` | `4df2823` | ported | `S3/CopyObjectFromSpecificVersionSource.cs` |
| `s3.copy-object-glacier-not-in-active-tier-error` | `4df2823` | ported | `S3/CopyObjectGlacierNotInActiveTierError.cs` |
| `s3.copy-object-glacier-source-error` | `4df2823` | ported | `S3/CopyObjectGlacierSourceError.cs` |
| `s3.copy-object-if-match-on-the-destination-refuses-a-stale-etag` | `4df2823` | ported | `S3/CopyObjectIfMatchOnTheDestinationRefusesAStaleEtag.cs` |
| `s3.copy-object-in-place-exclude-directive-strips-the-objects-own-annotations` | `5861b92` | ported | `S3/CopyObjectInPlaceExcludeDirectiveStripsTheObjectsOwnAnnotations.cs` |
| `s3.copy-object-in-place-replace-overwrites-shared-metadata-keys-without-merging` | `5861b92` | ported | `S3/CopyObjectInPlaceReplaceOverwritesSharedMetadataKeysWithoutMerging.cs` |
| `s3.copy-object-into-a-directory-bucket-with-the-copy-annotation-directive-rejected` | `5861b92` | ported | `S3/CopyObjectIntoADirectoryBucketWithTheCopyAnnotationDirectiveRejected.cs` |
| `s3.copy-object-into-directory-bucket-rejects-source-tags-and-destination-ssec` | `abd0811` | ported | `S3/CopyObjectIntoDirectoryBucketRejectsSourceTagsAndDestinationSsec.cs` |
| `s3.copy-object-into-express-onezone-class-on-a-general-purpose-bucket-rejected` | `5861b92` | ported | `S3/CopyObjectIntoExpressOnezoneClassOnAGeneralPurposeBucketRejected.cs` |
| `s3.copy-object-leaves-the-source-legal-hold-behind-unless-the-copy-requests-one` | `f50b34c` | ported | `S3/CopyObjectLeavesTheSourceLegalHoldBehindUnlessTheCopyRequestsOne.cs` |
| `s3.copy-object-legal-hold-header-into-bucket-without-object-lock-rejected` | `5861b92` | ported | `S3/CopyObjectLegalHoldHeaderIntoBucketWithoutObjectLockRejected.cs` |
| `s3.copy-object-lowercase-sse-algorithm-rejected-and-writes-no-copy` | `5861b92` | ported | `S3/CopyObjectLowercaseSseAlgorithmRejectedAndWritesNoCopy.cs` |
| `s3.copy-object-md5-algorithm-rehashes-a-crc32-source` | `5861b92` | ported | `S3/CopyObjectMd5AlgorithmRehashesACrc32Source.cs` |
| `s3.copy-object-metadata-copy` | `4df2823` | ported | `S3/CopyObjectMetadataCopy.cs` |
| `s3.copy-object-metadata-replace` | `4df2823` | ported | `S3/CopyObjectMetadataReplace.cs` |
| `s3.copy-object-missing-source-permission-denied` | `4df2823` | ported | `S3/CopyObjectMissingSourcePermissionDenied.cs` |
| `s3.copy-object-not-in-active-tier-rejected` | `4df2823` | ported | `S3/CopyObjectNotInActiveTierRejected.cs` |
| `s3.copy-object-of-a-folder-marker-copies-only-the-marker` | `5861b92` | ported | `S3/CopyObjectOfAFolderMarkerCopiesOnlyTheMarker.cs` |
| `s3.copy-object-onto-itself-changing-only-the-annotation-directive-rejected` | `5861b92` | ported | `S3/CopyObjectOntoItselfChangingOnlyTheAnnotationDirectiveRejected.cs` |
| `s3.copy-object-onto-itself-toggles-the-bucket-key-of-an-existing-object` | `5861b92` | not ported | KMS keys |
| `s3.copy-object-refuses-a-source-one-byte-over-5-gib-and-copies-one-at-5-gib` | `5861b92` | known gap: S3ObjectSize | `S3/CopyObjectRefusesASourceOneByteOver5GibAndCopiesOneAt5Gib.cs` |
| `s3.copy-object-replace-tagging-over-length-value-rejected` | `5861b92` | ported | `S3/CopyObjectReplaceTaggingOverLengthValueRejected.cs` |
| `s3.copy-object-same-bucket` | `4df2823` | ported | `S3/CopyObjectSameBucket.cs` |
| `s3.copy-object-source-if-match-mismatch-rejected` | `4df2823` | ported | `S3/CopyObjectSourceIfMatchMismatchRejected.cs` |
| `s3.copy-object-ssec-source-with-a-non-aes256-algorithm-rejected` | `5861b92` | ported | `S3/CopyObjectSsecSourceWithANonAes256AlgorithmRejected.cs` |
| `s3.copy-object-to-a-destination-key-over-1024-bytes-rejected` | `f50b34c` | ported | `S3/CopyObjectToADestinationKeyOver1024BytesRejected.cs` |
| `s3.copy-object-to-itself-no-change-rejected` | `4df2823` | ported | `S3/CopyObjectToItselfNoChangeRejected.cs` |
| `s3.copy-object-under-if-none-match-policy` | `4df2823` | ported | `S3/CopyObjectUnderIfNoneMatchPolicy.cs` |
| `s3.copy-object-unknown-annotation-directive-rejected` | `5861b92` | ported | `S3/CopyObjectUnknownAnnotationDirectiveRejected.cs` |
| `s3.copy-object-unknown-tagging-directive-rejected` | `5861b92` | ported | `S3/CopyObjectUnknownTaggingDirectiveRejected.cs` |
| `s3.copy-object-unrecognized-checksum-algorithm-rejected` | `abd0811` | ported | `S3/CopyObjectUnrecognizedChecksumAlgorithmRejected.cs` |
| `s3.copy-of-a-retained-object-has-no-retention-rejected` | `f50b34c` | ported | `S3/CopyOfARetainedObjectHasNoRetentionRejected.cs` |
| `s3.copy-of-an-archived-noncurrent-version-rejected-while-the-current-version-copies` | `f50b34c` | ported | `S3/CopyOfAnArchivedNoncurrentVersionRejectedWhileTheCurrentVersionCopies.cs` |
| `s3.copy-source-if-none-match-tests-the-addressed-version-rejected` | `f50b34c` | ported | `S3/CopySourceIfNoneMatchTestsTheAddressedVersionRejected.cs` |
| `s3.cors-allowed-header-with-two-wildcards-rejected` | `5861b92` | ported | `S3/CorsAllowedHeaderWithTwoWildcardsRejected.cs` |
| `s3.cors-browser-form-post-upload-with-origin-stores-the-bytes-and-grants-the-rule` | `abd0811` | ported | `S3/CorsBrowserFormPostUploadWithOriginStoresTheBytesAndGrantsTheRule.cs` |
| `s3.cors-configuration-roundtrip` | `4df2823` | ported | `S3/CorsConfigurationRoundtrip.cs` |
| `s3.cors-delete` | `4df2823` | ported | `S3/CorsDelete.cs` |
| `s3.cors-expose-headers-names-only-the-listed-metadata-header` | `abd0811` | ported | `S3/CorsExposeHeadersNamesOnlyTheListedMetadataHeader.cs` |
| `s3.cors-first-matching-rule-governs-presigned-get` | `abd0811` | ported | `S3/CorsFirstMatchingRuleGovernsPresignedGet.cs` |
| `s3.cors-headers-on-header-signed-requests-follow-the-bucket-rule` | `5861b92` | ported | `S3/CorsHeadersOnHeaderSignedRequestsFollowTheBucketRule.cs` |
| `s3.cors-max-age-absent-from-the-rule-is-not-invented-on-the-preflight` | `abd0811` | ported | `S3/CorsMaxAgeAbsentFromTheRuleIsNotInventedOnThePreflight.cs` |
| `s3.cors-preflight-allowed-origin-returns-rule-headers` | `4df2823` | ported | `S3/CorsPreflightAllowedOriginReturnsRuleHeaders.cs` |
| `s3.cors-preflight-asking-any-header-of-a-rule-without-allowed-headers-rejected` | `5861b92` | ported | `S3/CorsPreflightAskingAnyHeaderOfARuleWithoutAllowedHeadersRejected.cs` |
| `s3.cors-preflight-disallowed-method-rejected-allowed-method-passes` | `4df2823` | ported | `S3/CorsPreflightDisallowedMethodRejectedAllowedMethodPasses.cs` |
| `s3.cors-preflight-disallowed-origin-rejected-allowed-origin-passes` | `4df2823` | ported | `S3/CorsPreflightDisallowedOriginRejectedAllowedOriginPasses.cs` |
| `s3.cors-preflight-for-a-method-only-another-origins-rule-allows-rejected` | `5861b92` | ported | `S3/CorsPreflightForAMethodOnlyAnotherOriginsRuleAllowsRejected.cs` |
| `s3.cors-preflight-for-presigned-put-with-unlisted-request-header-rejected` | `abd0811` | ported | `S3/CorsPreflightForPresignedPutWithUnlistedRequestHeaderRejected.cs` |
| `s3.cors-preflight-header-outside-a-prefix-wildcard-allowed-header-rejected` | `5861b92` | ported | `S3/CorsPreflightHeaderOutsideAPrefixWildcardAllowedHeaderRejected.cs` |
| `s3.cors-preflight-names-only-the-requested-subset-of-the-allowed-headers` | `5861b92` | ported | `S3/CorsPreflightNamesOnlyTheRequestedSubsetOfTheAllowedHeaders.cs` |
| `s3.cors-preflight-on-bucket-without-cors-configuration-rejected` | `4df2823` | ported | `S3/CorsPreflightOnBucketWithoutCorsConfigurationRejected.cs` |
| `s3.cors-preflight-on-presigned-put-url-answers-rule-headers` | `abd0811` | ported | `S3/CorsPreflightOnPresignedPutUrlAnswersRuleHeaders.cs` |
| `s3.cors-preflight-refused-after-delete-bucket-cors` | `4df2823` | ported | `S3/CorsPreflightRefusedAfterDeleteBucketCors.cs` |
| `s3.cors-preflight-serves-each-rules-stored-max-age-and-exposed-headers` | `f50b34c` | ported | `S3/CorsPreflightServesEachRulesStoredMaxAgeAndExposedHeaders.cs` |
| `s3.cors-preflight-subdomain-scheme-mismatch-rejected-without-cors-headers` | `abd0811` | ported | `S3/CorsPreflightSubdomainSchemeMismatchRejectedWithoutCorsHeaders.cs` |
| `s3.cors-preflight-subdomain-wildcard-blocks-unrelated-origin` | `5861b92` | ported | `S3/CorsPreflightSubdomainWildcardBlocksUnrelatedOrigin.cs` |
| `s3.cors-preflight-two-rules-grant-each-origin-its-own-methods-and-headers` | `5861b92` | ported | `S3/CorsPreflightTwoRulesGrantEachOriginItsOwnMethodsAndHeaders.cs` |
| `s3.cors-preflight-under-a-star-allowed-header-grants-every-requested-header` | `5861b92` | ported | `S3/CorsPreflightUnderAStarAllowedHeaderGrantsEveryRequestedHeader.cs` |
| `s3.cors-preflight-without-a-request-method-header-rejected` | `abd0811` | ported | `S3/CorsPreflightWithoutARequestMethodHeaderRejected.cs` |
| `s3.cors-presigned-delete-with-origin-removes-the-object-and-grants-the-rule` | `abd0811` | ported | `S3/CorsPresignedDeleteWithOriginRemovesTheObjectAndGrantsTheRule.cs` |
| `s3.cors-presigned-get-from-the-allowed-origin-without-its-port-rejected` | `abd0811` | ported | `S3/CorsPresignedGetFromTheAllowedOriginWithoutItsPortRejected.cs` |
| `s3.cors-presigned-get-from-unlisted-origin-rejected-without-cors-headers` | `abd0811` | ported | `S3/CorsPresignedGetFromUnlistedOriginRejectedWithoutCorsHeaders.cs` |
| `s3.cors-presigned-get-of-missing-key-rejected-with-cors-headers` | `abd0811` | ported | `S3/CorsPresignedGetOfMissingKeyRejectedWithCorsHeaders.cs` |
| `s3.cors-presigned-get-under-wildcard-origin-rule-answers-star-without-credentials` | `abd0811` | ported | `S3/CorsPresignedGetUnderWildcardOriginRuleAnswersStarWithoutCredentials.cs` |
| `s3.cors-presigned-get-with-tampered-signature-rejected-with-cors-headers` | `abd0811` | ported | `S3/CorsPresignedGetWithTamperedSignatureRejectedWithCorsHeaders.cs` |
| `s3.cors-presigned-get-without-origin-on-configured-bucket-has-no-cors-headers` | `abd0811` | ported | `S3/CorsPresignedGetWithoutOriginOnConfiguredBucketHasNoCorsHeaders.cs` |
| `s3.cors-presigned-head-carries-the-rule-headers-on-a-hit-and-on-a-miss` | `abd0811` | ported | `S3/CorsPresignedHeadCarriesTheRuleHeadersOnAHitAndOnAMiss.cs` |
| `s3.cors-presigned-put-and-get-with-origin-carry-allow-origin` | `4df2823` | ported | `S3/CorsPresignedPutAndGetWithOriginCarryAllowOrigin.cs` |
| `s3.cors-presigned-put-from-origin-whose-rule-omits-put-rejected-without-cors-headers` | `abd0811` | ported | `S3/CorsPresignedPutFromOriginWhoseRuleOmitsPutRejectedWithoutCorsHeaders.cs` |
| `s3.cors-presigned-put-under-subdomain-wildcard-rule-echoes-the-origin` | `abd0811` | ported | `S3/CorsPresignedPutUnderSubdomainWildcardRuleEchoesTheOrigin.cs` |
| `s3.cors-presigned-with-origin-without-cors-config-no-cors-headers` | `4df2823` | ported | `S3/CorsPresignedWithOriginWithoutCorsConfigNoCorsHeaders.cs` |
| `s3.cors-wildcard-rule-answers-a-named-origin-for-a-method-its-own-rule-lacks` | `5861b92` | ported | `S3/CorsWildcardRuleAnswersANamedOriginForAMethodItsOwnRuleLacks.cs` |
| `s3.crc32-multipart-default-composite-vs-full-object-checksum` | `abd0811` | ported | `S3/Crc32MultipartDefaultCompositeVsFullObjectChecksum.cs` |
| `s3.create-bucket-directory-name-zone-unlike-its-location-rejected` | `5861b92` | ported | `S3/CreateBucketDirectoryNameZoneUnlikeItsLocationRejected.cs` |
| `s3.create-bucket-invalid-name-rejected` | `4df2823` | ported | `S3/CreateBucketInvalidNameRejected.cs` |
| `s3.create-bucket-invalid-name-variants-rejected` | `4df2823` | ported | `S3/CreateBucketInvalidNameVariantsRejected.cs` |
| `s3.create-bucket-metadata-table-configuration-name-conflict-rejected` | `4df2823` | ported | `S3/CreateBucketMetadataTableConfigurationNameConflictRejected.cs` |
| `s3.create-bucket-name-of-sixty-four-characters-rejected-at-sixty-three-accepted` | `5861b92` | ported | `S3/CreateBucketNameOfSixtyFourCharactersRejectedAtSixtyThreeAccepted.cs` |
| `s3.create-bucket-name-with-a-leading-or-trailing-period-rejected` | `5861b92` | ported | `S3/CreateBucketNameWithALeadingOrTrailingPeriodRejected.cs` |
| `s3.create-bucket-reserved-prefix-or-suffix-rejected` | `abd0811` | ported | `S3/CreateBucketReservedPrefixOrSuffixRejected.cs` |
| `s3.create-bucket-tag-with-an-empty-key-rejected-and-bucket-not-created` | `5861b92` | ported | `S3/CreateBucketTagWithAnEmptyKeyRejectedAndBucketNotCreated.cs` |
| `s3.create-bucket-unknown-data-redundancy-rejected` | `5861b92` | ported | `S3/CreateBucketUnknownDataRedundancyRejected.cs` |
| `s3.create-bucket-unknown-location-constraint-rejected` | `5861b92` | ported | `S3/CreateBucketUnknownLocationConstraintRejected.cs` |
| `s3.create-bucket-unknown-namespace-rejected` | `5861b92` | ported | `S3/CreateBucketUnknownNamespaceRejected.cs` |
| `s3.create-bucket-unlisted-bucket-type-rejected` | `5861b92` | ported | `S3/CreateBucketUnlistedBucketTypeRejected.cs` |
| `s3.create-bucket-with-an-unknown-location-type-rejected-and-bucket-not-created` | `5861b92` | ported | `S3/CreateBucketWithAnUnknownLocationTypeRejectedAndBucketNotCreated.cs` |
| `s3.create-bucket-with-fifty-one-tags-rejected` | `5861b92` | ported | `S3/CreateBucketWithFiftyOneTagsRejected.cs` |
| `s3.create-bucket-with-reserved-aws-prefixed-tag-rejected-and-not-created` | `5861b92` | ported | `S3/CreateBucketWithReservedAwsPrefixedTagRejectedAndNotCreated.cs` |
| `s3.create-directory-bucket-in-an-unsupported-oregon-zone-rejected` | `5861b92` | ported | `S3/CreateDirectoryBucketInAnUnsupportedOregonZoneRejected.cs` |
| `s3.create-directory-bucket-local-zone-type-naming-an-availability-zone-rejected` | `5861b92` | ported | `S3/CreateDirectoryBucketLocalZoneTypeNamingAnAvailabilityZoneRejected.cs` |
| `s3.create-directory-bucket-with-a-zone-id-unlike-its-location-rejected` | `5861b92` | ported | `S3/CreateDirectoryBucketWithAZoneIdUnlikeItsLocationRejected.cs` |
| `s3.create-multipart-upload-customer-key-with-server-side-encryption-header-rejected` | `5861b92` | ported | `S3/CreateMultipartUploadCustomerKeyWithServerSideEncryptionHeaderRejected.cs` |
| `s3.create-multipart-upload-in-express-onezone-class-on-a-general-purpose-bucket-rejected` | `5861b92` | ported | `S3/CreateMultipartUploadInExpressOnezoneClassOnAGeneralPurposeBucketRejected.cs` |
| `s3.create-multipart-upload-key-over-1024-bytes-rejected-and-no-upload-opened` | `f50b34c` | ported | `S3/CreateMultipartUploadKeyOver1024BytesRejectedAndNoUploadOpened.cs` |
| `s3.create-multipart-upload-md5-with-full-object-type-rejected` | `5861b92` | ported | `S3/CreateMultipartUploadMd5WithFullObjectTypeRejected.cs` |
| `s3.create-multipart-upload-over-length-tag-key-rejected` | `5861b92` | ported | `S3/CreateMultipartUploadOverLengthTagKeyRejected.cs` |
| `s3.create-multipart-upload-user-metadata-over-two-kib-rejected-and-no-upload-opened` | `f50b34c` | ported | `S3/CreateMultipartUploadUserMetadataOverTwoKibRejectedAndNoUploadOpened.cs` |
| `s3.create-session-encryption-context-other-than-bucket-arn-rejected` | `5861b92` | ported | `S3/CreateSessionEncryptionContextOtherThanBucketArnRejected.cs` |
| `s3.create-session-encryption-override-of-bucket-default-rejected` | `5861b92` | ported | `S3/CreateSessionEncryptionOverrideOfBucketDefaultRejected.cs` |
| `s3.create-session-encryption-override-rejected` | `5861b92` | ported | `S3/CreateSessionEncryptionOverrideRejected.cs` |
| `s3.create-session-express-zone` | `abd0811` | ported | `S3/CreateSessionExpressZone.cs` |
| `s3.create-session-kms-override-on-sse-s3-directory-bucket-rejected` | `5861b92` | ported | `S3/CreateSessionKmsOverrideOnSseS3DirectoryBucketRejected.cs` |
| `s3.create-session-no-such-bucket` | `abd0811` | ported | `S3/CreateSessionNoSuchBucket.cs` |
| `s3.create-session-nosuchbucket` | `4df2823` | ported | `S3/CreateSessionNosuchbucketGeneralPurposeBucket.cs` |
| `s3.create-session-other-kms-key-on-sse-kms-directory-bucket-rejected` | `5861b92` | ported | `S3/CreateSessionOtherKmsKeyOnSseKmsDirectoryBucketRejected.cs` |
| `s3.create-session-roundtrip` | `abd0811` | ported | `S3/CreateSessionRoundtrip.cs` |
| `s3.create-session-sse-s3-setting-encrypts-header-less-writes-over-kms-default` | `5861b92` | ported | `S3/CreateSessionSseS3SettingEncryptsHeaderLessWritesOverKmsDefault.cs` |
| `s3.create-session-token-ttl` | `abd0811` | ported | `S3/CreateSessionTokenTtl.cs` |
| `s3.custom-delimiter-groups-on-a-non-slash-string` | `5861b92` | ported | `S3/CustomDelimiterGroupsOnANonSlashString.cs` |
| `s3.dated-expiration-header-withdrawn-when-lifecycle-configuration-deleted` | `5861b92` | ported | `S3/DatedExpirationHeaderWithdrawnWhenLifecycleConfigurationDeleted.cs` |
| `s3.deep-archive-restore-with-a-mismatched-sha512-rejected-and-the-matching-digest-accepted` | `5861b92` | ported | `S3/DeepArchiveRestoreWithAMismatchedSha512RejectedAndTheMatchingDigestAccepted.cs` |
| `s3.deep-s3-immutability-compliance-lock-extends-and-overwrites-but-weakening-rejected` | `4df2823` | ported | `S3/DeepS3ImmutabilityComplianceLockExtendsAndOverwritesButWeakeningRejected.cs` |
| `s3.deep-s3-immutability-composite-sha256-checksum-reports-parts` | `4df2823` | ported | `S3/DeepS3ImmutabilityCompositeSha256ChecksumReportsParts.cs` |
| `s3.deep-s3-immutability-copy-metadata-directive-replace-drops-unrestated` | `4df2823` | ported | `S3/DeepS3ImmutabilityCopyMetadataDirectiveReplaceDropsUnrestated.cs` |
| `s3.deep-s3-immutability-copy-tagging-directive-independent-of-metadata` | `4df2823` | ported | `S3/DeepS3ImmutabilityCopyTaggingDirectiveIndependentOfMetadata.cs` |
| `s3.deep-s3-immutability-copy-unknown-tagging-directive-rejected` | `4df2823` | ported | `S3/DeepS3ImmutabilityCopyUnknownTaggingDirectiveRejected.cs` |
| `s3.deep-s3-immutability-governance-bypass-without-permission-denied` | `4df2823` | ported | `S3/DeepS3ImmutabilityGovernanceBypassWithoutPermissionDenied.cs` |
| `s3.deep-s3-immutability-legal-hold-blocks-bypass-independent-of-retention-rejected` | `4df2823` | ported | `S3/DeepS3ImmutabilityLegalHoldBlocksBypassIndependentOfRetentionRejected.cs` |
| `s3.deep-s3-immutability-multipart-etag-is-md5-of-part-md5s` | `4df2823` | ported | `S3/DeepS3ImmutabilityMultipartEtagIsMd5OfPartMd5s.cs` |
| `s3.deep-s3-immutability-requester-pays-anonymous-with-payer-header-rejected` | `4df2823` | ported | `S3/DeepS3ImmutabilityRequesterPaysAnonymousWithPayerHeaderRejected.cs` |
| `s3.deep-s3-immutability-upload-part-wrong-sha256-rejected-slot-stays-empty` | `4df2823` | ported | `S3/DeepS3ImmutabilityUploadPartWrongSha256RejectedSlotStaysEmpty.cs` |
| `s3.deep-s3-storage-class-copy-in-place-to-deep-archive-closes-reads` | `4df2823` | ported | `S3/DeepS3StorageClassCopyInPlaceToDeepArchiveClosesReads.cs` |
| `s3.deep-s3-storage-class-deep-archive-expedited-restore-rejected` | `4df2823` | ported | `S3/DeepS3StorageClassDeepArchiveExpeditedRestoreRejected.cs` |
| `s3.deep-s3-storage-class-deep-archive-get-rejected` | `4df2823` | ported | `S3/DeepS3StorageClassDeepArchiveGetRejected.cs` |
| `s3.deep-s3-storage-class-express-onezone-class-put-rejected` | `4df2823` | ported | `S3/DeepS3StorageClassExpressOnezoneClassPutRejected.cs` |
| `s3.deep-s3-storage-class-glacier-ir-restore-rejected` | `4df2823` | ported | `S3/DeepS3StorageClassGlacierIrRestoreRejected.cs` |
| `s3.deep-s3-storage-class-lifecycle-transition-colder-before-warmer-rejected` | `4df2823` | ported | `S3/DeepS3StorageClassLifecycleTransitionColderBeforeWarmerRejected.cs` |
| `s3.deep-s3-storage-class-lifecycle-transition-glacier-to-deep-archive-gap-rejected` | `4df2823` | ported | `S3/DeepS3StorageClassLifecycleTransitionGlacierToDeepArchiveGapRejected.cs` |
| `s3.deep-s3-storage-class-lifecycle-transition-ia-to-glacier-gap-rejected` | `4df2823` | ported | `S3/DeepS3StorageClassLifecycleTransitionIaToGlacierGapRejected.cs` |
| `s3.deep-s3-storage-class-lifecycle-transition-invalid-target-rejected` | `4df2823` | ported | `S3/DeepS3StorageClassLifecycleTransitionInvalidTargetRejected.cs` |
| `s3.deep-s3-storage-class-multipart-class-complete-after-abort-rejected` | `4df2823` | ported | `S3/DeepS3StorageClassMultipartClassCompleteAfterAbortRejected.cs` |
| `s3.deep-s3-storage-class-noncurrent-expiration-zero-days-rejected` | `4df2823` | ported | `S3/DeepS3StorageClassNoncurrentExpirationZeroDaysRejected.cs` |
| `s3.deep-s3-storage-class-onezone-ia-intelligent-tiering-direct-put` | `4df2823` | ported | `S3/DeepS3StorageClassOnezoneIaIntelligentTieringDirectPut.cs` |
| `s3.deep-s3-storage-class-outposts-class-put-rejected` | `4df2823` | ported | `S3/DeepS3StorageClassOutpostsClassPutRejected.cs` |
| `s3.deep-s3-storage-class-restore-tier-downgrade-rejected` | `4df2823` | ported | `S3/DeepS3StorageClassRestoreTierDowngradeRejected.cs` |
| `s3.deep-s3-storage-class-restore-zero-days-rejected` | `4df2823` | ported | `S3/DeepS3StorageClassRestoreZeroDaysRejected.cs` |
| `s3.deep-s3-storage-class-versioned-expiration-rule-targets-current-version` | `4df2823` | ported | `S3/DeepS3StorageClassVersionedExpirationRuleTargetsCurrentVersion.cs` |
| `s3.default-encryption-under-rsa-key-refuses-headerless-put-object` | `5861b92` | not ported | KMS keys |
| `s3.default-retention-mode-outside-governance-and-compliance-rejected` | `5861b92` | ported | `S3/DefaultRetentionModeOutsideGovernanceAndComplianceRejected.cs` |
| `s3.delete-bucket-encryption-writes-later-objects-as-sse-s3` | `5861b92` | not ported | KMS keys |
| `s3.delete-bucket-holding-only-a-delete-marker-rejected-bucket-not-empty` | `4df2823` | ported | `S3/DeleteBucketHoldingOnlyADeleteMarkerRejectedBucketNotEmpty.cs` |
| `s3.delete-bucket-holding-only-an-open-multipart-upload` | `f50b34c` | ported | `S3/DeleteBucketHoldingOnlyAnOpenMultipartUpload.cs` |
| `s3.delete-bucket-holding-only-noncurrent-versions-rejected` | `5861b92` | ported | `S3/DeleteBucketHoldingOnlyNoncurrentVersionsRejected.cs` |
| `s3.delete-bucket-policy-denied-leaves-the-policy-a-twin-role-deletes-it` | `abd0811` | ported | `S3/DeleteBucketPolicyDeniedLeavesThePolicyATwinRoleDeletesIt.cs` |
| `s3.delete-bucket-with-metadata-table-configuration-blocked` | `4df2823` | ported | `S3/DeleteBucketWithMetadataTableConfigurationBlocked.cs` |
| `s3.delete-marker-hides-a-subdirectory-only-from-the-current-listing` | `5861b92` | ported | `S3/DeleteMarkerHidesASubdirectoryOnlyFromTheCurrentListing.cs` |
| `s3.delete-nonempty-bucket-rejected-across-20-bucket-fanout` | `4df2823` | ported | `S3/DeleteNonemptyBucketRejectedAcross20BucketFanout.cs` |
| `s3.delete-object-annotation-error-paths` | `4df2823` | ported | `S3/DeleteObjectAnnotationErrorPaths.cs` |
| `s3.delete-object-annotation-missing-rejected` | `4df2823` | ported | `S3/DeleteObjectAnnotationMissingRejected.cs` |
| `s3.delete-object-nonexistent-idempotent` | `4df2823` | ported | `S3/DeleteObjectNonexistentIdempotent.cs` |
| `s3.delete-object-on-slash-key-beside-folder-object-leaves-bucket-and-folder` | `f50b34c` | ported | `S3/DeleteObjectOnSlashKeyBesideFolderObjectLeavesBucketAndFolder.cs` |
| `s3.delete-object-policy-requires-if-match-header` | `4df2823` | ported | `S3/DeleteObjectPolicyRequiresIfMatchHeader.cs` |
| `s3.delete-object-tagging-addressed-to-a-delete-marker-rejected` | `5861b92` | ported | `S3/DeleteObjectTaggingAddressedToADeleteMarkerRejected.cs` |
| `s3.delete-object-tagging-on-delete-marker-version-rejected` | `5861b92` | ported | `S3/DeleteObjectTaggingOnDeleteMarkerVersionRejected.cs` |
| `s3.delete-object-under-legal-hold-rejected` | `4df2823` | ported | `S3/DeleteObjectUnderLegalHoldRejected.cs` |
| `s3.delete-object-under-retention-rejected` | `4df2823` | ported | `S3/DeleteObjectUnderRetentionRejected.cs` |
| `s3.delete-objects-1001-entries-naming-one-key-rejected` | `8105249` | ported | `S3/DeleteObjects1001EntriesNamingOneKeyRejected.cs` |
| `s3.delete-objects-bypass-still-refuses-a-legal-hold-version-entry` | `5861b92` | ported | `S3/DeleteObjectsBypassStillRefusesALegalHoldVersionEntry.cs` |
| `s3.delete-objects-conditional-etag-mismatch-survives` | `4df2823` | ported | `S3/DeleteObjectsConditionalEtagMismatchSurvives.cs` |
| `s3.delete-objects-crc32c-mismatch-rejected-and-deletes-nothing` | `5861b92` | ported | `S3/DeleteObjectsCrc32cMismatchRejectedAndDeletesNothing.cs` |
| `s3.delete-objects-empty-list-rejected` | `4df2823` | ported | `S3/DeleteObjectsEmptyListRejected.cs` |
| `s3.delete-objects-exceeds-max-keys-rejected` | `4df2823` | ported | `S3/DeleteObjectsExceedsMaxKeysRejected.cs` |
| `s3.delete-objects-key-entry-and-version-entry-for-one-key-both-apply` | `8105249` | ported | `S3/DeleteObjectsKeyEntryAndVersionEntryForOneKeyBothApply.cs` |
| `s3.delete-objects-key-listed-twice-with-a-stale-etag-rejected` | `8105249` | ported | `S3/DeleteObjectsKeyListedTwiceWithAStaleEtagRejected.cs` |
| `s3.delete-objects-naming-one-key-twice-writes-one-delete-marker` | `8105249` | ported | `S3/DeleteObjectsNamingOneKeyTwiceWritesOneDeleteMarker.cs` |
| `s3.delete-objects-partial-failure` | `4df2823` | ported | `S3/DeleteObjectsPartialFailure.cs` |
| `s3.delete-objects-policy-denied-key-reported-in-errors-beside-deleted-keys` | `f50b34c` | ported | `S3/DeleteObjectsPolicyDeniedKeyReportedInErrorsBesideDeletedKeys.cs` |
| `s3.delete-objects-prefix-deny-policy-refuses-only-the-denied-keys` | `f50b34c` | ported | `S3/DeleteObjectsPrefixDenyPolicyRefusesOnlyTheDeniedKeys.cs` |
| `s3.delete-objects-quiet-mode` | `4df2823` | ported | `S3/DeleteObjectsQuietMode.cs` |
| `s3.delete-objects-refuses-a-checksum-algorithm-outside-its-enum` | `763441b` | ported | `S3/DeleteObjectsRefusesAChecksumAlgorithmOutsideItsEnum.cs` |
| `s3.delete-objects-reports-a-denied-version-and-an-unknown-version-each-at-its-own-entry` | `8105249` | ported | `S3/DeleteObjectsReportsADeniedVersionAndAnUnknownVersionEachAtItsOwnEntry.cs` |
| `s3.delete-objects-sha256-body-mismatch-rejected-and-deletes-nothing` | `5861b92` | ported | `S3/DeleteObjectsSha256BodyMismatchRejectedAndDeletesNothing.cs` |
| `s3.delete-objects-spares-a-key-written-under-the-prefix-after-listing` | `5861b92` | ported | `S3/DeleteObjectsSparesAKeyWrittenUnderThePrefixAfterListing.cs` |
| `s3.delete-objects-stale-xxhash64-digest-rejected-while-its-own-digest-deletes` | `f50b34c` | ported | `S3/DeleteObjectsStaleXxhash64DigestRejectedWhileItsOwnDigestDeletes.cs` |
| `s3.delete-objects-that-misses-one-key-leaves-delete-bucket-refused` | `4df2823` | ported | `S3/DeleteObjectsThatMissesOneKeyLeavesDeleteBucketRefused.cs` |
| `s3.delete-objects-with-a-key-listed-twice-removes-it-without-errors` | `8105249` | ported | `S3/DeleteObjectsWithAKeyListedTwiceRemovesItWithoutErrors.cs` |
| `s3.delete-objects-with-a-mismatched-crc32-checksum-rejected-and-no-delete-marker-lands` | `5861b92` | ported | `S3/DeleteObjectsWithAMismatchedCrc32ChecksumRejectedAndNoDeleteMarkerLands.cs` |
| `s3.delete-objects-with-a-mismatched-md5-checksum-rejected-and-keys-survive` | `5861b92` | ported | `S3/DeleteObjectsWithAMismatchedMd5ChecksumRejectedAndKeysSurvive.cs` |
| `s3.delete-objects-with-a-wrong-sha512-request-checksum-rejected` | `5861b92` | ported | `S3/DeleteObjectsWithAWrongSha512RequestChecksumRejected.cs` |
| `s3.delete-objects-without-any-integrity-header-rejected-and-keys-kept` | `8105249` | ported | `S3/DeleteObjectsWithoutAnyIntegrityHeaderRejectedAndKeysKept.cs` |
| `s3.delete-objects-wrong-crc64nvme-body-checksum-rejected-and-keys-survive` | `5861b92` | ported | `S3/DeleteObjectsWrongCrc64nvmeBodyChecksumRejectedAndKeysSurvive.cs` |
| `s3.delete-objects-xxhash128-header-of-the-wrong-width-rejected-and-verbose-delete-names-absent-keys` | `f50b34c` | ported | `S3/DeleteObjectsXxhash128HeaderOfTheWrongWidthRejectedAndVerboseDeleteNamesAbsentKeys.cs` |
| `s3.delete-objects-xxhash3-digest-of-a-padded-body-rejected-then-quiet-delete-leaves-markers` | `f50b34c` | ported | `S3/DeleteObjectsXxhash3DigestOfAPaddedBodyRejectedThenQuietDeleteLeavesMarkers.cs` |
| `s3.delete-objects-xxhash64-header-holding-an-xxh3-digest-rejected-then-version-delete-reverts-latest` | `f50b34c` | ported | `S3/DeleteObjectsXxhash64HeaderHoldingAnXxh3DigestRejectedThenVersionDeleteRevertsLatest.cs` |
| `s3.deleted-bucket-name-recreates-as-an-empty-unconfigured-bucket` | `5861b92` | ported | `S3/DeletedBucketNameRecreatesAsAnEmptyUnconfiguredBucket.cs` |
| `s3.deleted-bucket-recreated-under-its-name-keeps-none-of-its-configuration` | `5861b92` | ported | `S3/DeletedBucketRecreatedUnderItsNameKeepsNoneOfItsConfiguration.cs` |
| `s3.deleting-the-only-object-under-a-nested-prefix-removes-its-implied-directories` | `4df2823` | ported | `S3/DeletingTheOnlyObjectUnderANestedPrefixRemovesItsImpliedDirectories.cs` |
| `s3.delimiter-listing-of-the-seeded-estate-names-its-one-subdirectory` | `5861b92` | ported | `S3/DelimiterListingOfTheSeededEstateNamesItsOneSubdirectory.cs` |
| `s3.delimiter-listing-returns-immediate-prefixes-only` | `5861b92` | ported | `S3/DelimiterListingReturnsImmediatePrefixesOnly.cs` |
| `s3.deploy-s3-1-bucket-update-versioning-policy-rename` | `4df2823` | not ported | CloudFormation stacks |
| `s3.deploy-s3-1-rename-onto-owned-bucket-rejected` | `4df2823` | not ported | CloudFormation stacks |
| `s3.deploy-s3-bucket-default-encryption-applied` | `4df2823` | not ported | CloudFormation stacks |
| `s3.deploy-s3-bucket-public-access-block-enforced-rejected` | `4df2823` | not ported | CloudFormation stacks |
| `s3.deploy-s3-bucket-versioning-behavior` | `4df2823` | not ported | CloudFormation stacks |
| `s3.directory-access-point-alias-writes-land-in-the-bucket-and-survive-its-delete` | `5861b92` | not ported | S3 Control access points |
| `s3.directory-bucket-abort-multipart-upload-discards-only-that-upload` | `5861b92` | ported | `S3/DirectoryBucketAbortMultipartUploadDiscardsOnlyThatUpload.cs` |
| `s3.directory-bucket-abort-multipart-upload-if-match-initiated-time-mismatch-rejected` | `5861b92` | ported | `S3/DirectoryBucketAbortMultipartUploadIfMatchInitiatedTimeMismatchRejected.cs` |
| `s3.directory-bucket-abort-with-stale-initiated-time-rejected` | `5861b92` | ported | `S3/DirectoryBucketAbortWithStaleInitiatedTimeRejected.cs` |
| `s3.directory-bucket-acl-and-object-writer-ownership-rejected` | `5861b92` | ported | `S3/DirectoryBucketAclAndObjectWriterOwnershipRejected.cs` |
| `s3.directory-bucket-base-name-hyphen-at-either-end-rejected` | `5861b92` | ported | `S3/DirectoryBucketBaseNameHyphenAtEitherEndRejected.cs` |
| `s3.directory-bucket-complete-multipart-under-another-zone-id-name-rejected` | `5861b92` | ported | `S3/DirectoryBucketCompleteMultipartUnderAnotherZoneIdNameRejected.cs` |
| `s3.directory-bucket-complete-multipart-with-a-part-number-gap-rejected` | `5861b92` | ported | `S3/DirectoryBucketCompleteMultipartWithAPartNumberGapRejected.cs` |
| `s3.directory-bucket-complete-multipart-with-a-superseded-part-etag-rejected` | `5861b92` | ported | `S3/DirectoryBucketCompleteMultipartWithASupersededPartEtagRejected.cs` |
| `s3.directory-bucket-complete-multipart-with-nonconsecutive-part-numbers-rejected` | `5861b92` | ported | `S3/DirectoryBucketCompleteMultipartWithNonconsecutivePartNumbersRejected.cs` |
| `s3.directory-bucket-conditional-delete-of-an-absent-key-rejected-while-plain-delete-succeeds` | `5861b92` | ported | `S3/DirectoryBucketConditionalDeleteOfAnAbsentKeyRejectedWhilePlainDeleteSucceeds.cs` |
| `s3.directory-bucket-config-on-name-without-x-s3-suffix-rejected` | `5861b92` | ported | `S3/DirectoryBucketConfigOnNameWithoutXS3SuffixRejected.cs` |
| `s3.directory-bucket-default-encryption-asymmetric-kms-key-rejected` | `5861b92` | not ported | KMS keys |
| `s3.directory-bucket-default-kms-key-switch-to-another-key-rejected` | `5861b92` | ported | `S3/DirectoryBucketDefaultKmsKeySwitchToAnotherKeyRejected.cs` |
| `s3.directory-bucket-default-storage-class-rejected` | `f50b34c` | ported | `S3/DirectoryBucketDefaultStorageClassRejected.cs` |
| `s3.directory-bucket-delete-is-final-and-a-recreated-name-starts-empty` | `5861b92` | ported | `S3/DirectoryBucketDeleteIsFinalAndARecreatedNameStartsEmpty.cs` |
| `s3.directory-bucket-delete-object-if-match-last-modified-time-mismatch-rejected` | `5861b92` | ported | `S3/DirectoryBucketDeleteObjectIfMatchLastModifiedTimeMismatchRejected.cs` |
| `s3.directory-bucket-delete-object-if-match-size-mismatch-rejected` | `5861b92` | ported | `S3/DirectoryBucketDeleteObjectIfMatchSizeMismatchRejected.cs` |
| `s3.directory-bucket-delete-object-size-and-mtime-preconditions-rejected` | `5861b92` | ported | `S3/DirectoryBucketDeleteObjectSizeAndMtimePreconditionsRejected.cs` |
| `s3.directory-bucket-delete-objects-last-modified-time-mismatch-entry-rejected` | `5861b92` | ported | `S3/DirectoryBucketDeleteObjectsLastModifiedTimeMismatchEntryRejected.cs` |
| `s3.directory-bucket-delete-objects-size-mismatch-entry-rejected` | `5861b92` | ported | `S3/DirectoryBucketDeleteObjectsSizeMismatchEntryRejected.cs` |
| `s3.directory-bucket-delete-objects-size-mismatch-key-rejected-beside-a-deleted-match` | `5861b92` | ported | `S3/DirectoryBucketDeleteObjectsSizeMismatchKeyRejectedBesideADeletedMatch.cs` |
| `s3.directory-bucket-delete-objects-with-a-wrong-size-rejected-for-that-key-only` | `5861b92` | ported | `S3/DirectoryBucketDeleteObjectsWithAWrongSizeRejectedForThatKeyOnly.cs` |
| `s3.directory-bucket-delete-rejected-while-access-point-attached` | `5861b92` | not ported | S3 Control access points |
| `s3.directory-bucket-delete-with-a-stale-if-match-last-modified-time-rejected` | `5861b92` | ported | `S3/DirectoryBucketDeleteWithAStaleIfMatchLastModifiedTimeRejected.cs` |
| `s3.directory-bucket-delete-with-a-stored-object-rejected` | `5861b92` | ported | `S3/DirectoryBucketDeleteWithAStoredObjectRejected.cs` |
| `s3.directory-bucket-delete-with-a-wrong-if-match-size-rejected` | `5861b92` | ported | `S3/DirectoryBucketDeleteWithAWrongIfMatchSizeRejected.cs` |
| `s3.directory-bucket-delete-with-access-point-rejected` | `5861b92` | not ported | S3 Control access points |
| `s3.directory-bucket-delete-with-an-open-multipart-upload-rejected` | `5861b92` | ported | `S3/DirectoryBucketDeleteWithAnOpenMultipartUploadRejected.cs` |
| `s3.directory-bucket-delete-with-in-progress-multipart-upload-rejected` | `5861b92` | ported | `S3/DirectoryBucketDeleteWithInProgressMultipartUploadRejected.cs` |
| `s3.directory-bucket-delete-with-one-unmet-condition-of-three-rejected` | `5861b92` | ported | `S3/DirectoryBucketDeleteWithOneUnmetConditionOfThreeRejected.cs` |
| `s3.directory-bucket-get-notification-configuration-rejected` | `5861b92` | ported | `S3/DirectoryBucketGetNotificationConfigurationRejected.cs` |
| `s3.directory-bucket-get-object-non-null-version-id-rejected` | `5861b92` | ported | `S3/DirectoryBucketGetObjectNonNullVersionIdRejected.cs` |
| `s3.directory-bucket-get-versioning-rejected` | `5861b92` | ported | `S3/DirectoryBucketGetVersioningRejected.cs` |
| `s3.directory-bucket-head-bucket-reports-the-zone-and-region-its-name-encodes` | `5861b92` | ported | `S3/DirectoryBucketHeadBucketReportsTheZoneAndRegionItsNameEncodes.cs` |
| `s3.directory-bucket-in-an-unsupported-zone-id-rejected` | `5861b92` | ported | `S3/DirectoryBucketInAnUnsupportedZoneIdRejected.cs` |
| `s3.directory-bucket-inventory-unsupported-optional-field-rejected` | `5861b92` | ported | `S3/DirectoryBucketInventoryUnsupportedOptionalFieldRejected.cs` |
| `s3.directory-bucket-lifecycle-and-filter-with-inverted-size-bounds-rejected` | `5861b92` | ported | `S3/DirectoryBucketLifecycleAndFilterWithInvertedSizeBoundsRejected.cs` |
| `s3.directory-bucket-lifecycle-date-and-delete-marker-expiry-rejected` | `5861b92` | ported | `S3/DirectoryBucketLifecycleDateAndDeleteMarkerExpiryRejected.cs` |
| `s3.directory-bucket-lifecycle-keeps-expiration-and-rejects-a-transition` | `5861b92` | ported | `S3/DirectoryBucketLifecycleKeepsExpirationAndRejectsATransition.cs` |
| `s3.directory-bucket-lifecycle-put-stores-two-rules-in-one-call` | `5861b92` | ported | `S3/DirectoryBucketLifecyclePutStoresTwoRulesInOneCall.cs` |
| `s3.directory-bucket-lifecycle-tag-filter-rejected` | `5861b92` | ported | `S3/DirectoryBucketLifecycleTagFilterRejected.cs` |
| `s3.directory-bucket-lifecycle-transition-action-rejected` | `5861b92` | ported | `S3/DirectoryBucketLifecycleTransitionActionRejected.cs` |
| `s3.directory-bucket-lifecycle-transition-minimum-size-header-rejected` | `5861b92` | ported | `S3/DirectoryBucketLifecycleTransitionMinimumSizeHeaderRejected.cs` |
| `s3.directory-bucket-lifecycle-transition-rule-rejected` | `5861b92` | ported | `S3/DirectoryBucketLifecycleTransitionRuleRejected.cs` |
| `s3.directory-bucket-lifecycle-with-crc32-checksum-round-trips-and-deletes` | `5861b92` | ported | `S3/DirectoryBucketLifecycleWithCrc32ChecksumRoundTripsAndDeletes.cs` |
| `s3.directory-bucket-list-parts-tracks-overwritten-part-and-pages-by-marker` | `5861b92` | ported | `S3/DirectoryBucketListPartsTracksOverwrittenPartAndPagesByMarker.cs` |
| `s3.directory-bucket-list-uploads-unterminated-prefix-rejected` | `5861b92` | ported | `S3/DirectoryBucketListUploadsUnterminatedPrefixRejected.cs` |
| `s3.directory-bucket-lists-prefix-of-in-progress-multipart-upload` | `5861b92` | ported | `S3/DirectoryBucketListsPrefixOfInProgressMultipartUpload.cs` |
| `s3.directory-bucket-logging-calls-rejected` | `5861b92` | ported | `S3/DirectoryBucketLoggingCallsRejected.cs` |
| `s3.directory-bucket-multipart-aes256-header-on-sse-kms-default-rejected` | `5861b92` | ported | `S3/DirectoryBucketMultipartAes256HeaderOnSseKmsDefaultRejected.cs` |
| `s3.directory-bucket-multipart-complete-etag-is-not-an-md5-composite` | `abd0811` | ported | `S3/DirectoryBucketMultipartCompleteEtagIsNotAnMd5Composite.cs` |
| `s3.directory-bucket-multipart-crc32-composite-checksum-is-stored-on-the-object` | `5861b92` | ported | `S3/DirectoryBucketMultipartCrc32CompositeChecksumIsStoredOnTheObject.cs` |
| `s3.directory-bucket-multipart-kms-header-on-sse-s3-default-rejected` | `5861b92` | ported | `S3/DirectoryBucketMultipartKmsHeaderOnSseS3DefaultRejected.cs` |
| `s3.directory-bucket-multipart-upload-with-encryption-unlike-the-bucket-default-rejected` | `5861b92` | ported | `S3/DirectoryBucketMultipartUploadWithEncryptionUnlikeTheBucketDefaultRejected.cs` |
| `s3.directory-bucket-multipart-with-customer-provided-key-rejected` | `5861b92` | ported | `S3/DirectoryBucketMultipartWithCustomerProvidedKeyRejected.cs` |
| `s3.directory-bucket-name-naming-another-zone-rejected` | `5861b92` | ported | `S3/DirectoryBucketNameNamingAnotherZoneRejected.cs` |
| `s3.directory-bucket-name-naming-another-zone-than-its-location-rejected` | `5861b92` | ported | `S3/DirectoryBucketNameNamingAnotherZoneThanItsLocationRejected.cs` |
| `s3.directory-bucket-name-outside-lowercase-digits-hyphens-rejected` | `5861b92` | ported | `S3/DirectoryBucketNameOutsideLowercaseDigitsHyphensRejected.cs` |
| `s3.directory-bucket-name-over-sixty-three-characters-rejected` | `5861b92` | ported | `S3/DirectoryBucketNameOverSixtyThreeCharactersRejected.cs` |
| `s3.directory-bucket-name-taken-in-its-zone-rejected` | `5861b92` | ported | `S3/DirectoryBucketNameTakenInItsZoneRejected.cs` |
| `s3.directory-bucket-name-zone-mismatch-rejected` | `5861b92` | ported | `S3/DirectoryBucketNameZoneMismatchRejected.cs` |
| `s3.directory-bucket-object-annotations-rejected` | `5861b92` | ported | `S3/DirectoryBucketObjectAnnotationsRejected.cs` |
| `s3.directory-bucket-object-lock-rejected` | `5861b92` | ported | `S3/DirectoryBucketObjectLockRejected.cs` |
| `s3.directory-bucket-policy-admits-only-create-session-rejected` | `5861b92` | ported | `S3/DirectoryBucketPolicyAdmitsOnlyCreateSessionRejected.cs` |
| `s3.directory-bucket-put-bucket-acl-rejected` | `5861b92` | ported | `S3/DirectoryBucketPutBucketAclRejected.cs` |
| `s3.directory-bucket-put-object-acl-rejected` | `5861b92` | ported | `S3/DirectoryBucketPutObjectAclRejected.cs` |
| `s3.directory-bucket-put-object-ignores-event-hold-headers` | `8105249` | ported | `S3/DirectoryBucketPutObjectIgnoresEventHoldHeaders.cs` |
| `s3.directory-bucket-put-object-legal-hold-rejected` | `8105249` | ported | `S3/DirectoryBucketPutObjectLegalHoldRejected.cs` |
| `s3.directory-bucket-rejects-object-tagging-versioning-notification-and-replication` | `abd0811` | ported | `S3/DirectoryBucketRejectsObjectTaggingVersioningNotificationAndReplication.cs` |
| `s3.directory-bucket-reports-and-serves-from-the-zone-chosen-at-create` | `5861b92` | ported | `S3/DirectoryBucketReportsAndServesFromTheZoneChosenAtCreate.cs` |
| `s3.directory-bucket-second-customer-managed-key-rejected` | `5861b92` | ported | `S3/DirectoryBucketSecondCustomerManagedKeyRejected.cs` |
| `s3.directory-bucket-second-customer-managed-key-rejected-first-key-kept` | `5861b92` | ported | `S3/DirectoryBucketSecondCustomerManagedKeyRejectedFirstKeyKept.cs` |
| `s3.directory-bucket-size-conditioned-delete-of-an-absent-key-rejected` | `5861b92` | ported | `S3/DirectoryBucketSizeConditionedDeleteOfAnAbsentKeyRejected.cs` |
| `s3.directory-bucket-sse-kms-key-override-rejected` | `5861b92` | ported | `S3/DirectoryBucketSseKmsKeyOverrideRejected.cs` |
| `s3.directory-bucket-website-configuration-rejected` | `5861b92` | ported | `S3/DirectoryBucketWebsiteConfigurationRejected.cs` |
| `s3.directory-buckets-listing` | `abd0811` | ported | `S3/DirectoryBucketsListing.cs` |
| `s3.dsse-kms-bucket-default-under-an-asymmetric-key-put-object-rejected` | `5861b92` | not ported | KMS keys |
| `s3.dsse-kms-key-id-without-encryption-header-rejected` | `5861b92` | ported | `S3/DsseKmsKeyIdWithoutEncryptionHeaderRejected.cs` |
| `s3.dsse-kms-put-with-customer-key-id-encrypts-under-that-key` | `5861b92` | ported | `S3/DsseKmsPutWithCustomerKeyIdEncryptsUnderThatKey.cs` |
| `s3.e2e-b2b-commerce-summary-and-reports-lifecycle` | `5861b92` | not ported | CloudFormation stacks |
| `s3.e2e-create-s3-bucket-with-config-lifecycle` | `5861b92` | not ported | CloudFormation stacks |
| `s3.e2e-list-s3-bucket-subdirectories-lifecycle` | `5861b92` | not ported | CloudFormation stacks |
| `s3.e2e-log-rotation-pattern` | `4df2823` | ported | `S3/E2eLogRotationPattern.cs` |
| `s3.e2e-move-s3-contents-and-cleanup-lifecycle` | `5861b92` | ported | `S3/E2eMoveS3ContentsAndCleanupLifecycle.cs` |
| `s3.e2e-move-s3-contents-within-bucket-lifecycle` | `5861b92` | not ported | CloudFormation stacks |
| `s3.e2e-s3-lcp-list-buckets-with-lifecycle-policy-lifecycle` | `5861b92` | not ported | CloudFormation stacks |
| `s3.e2e-s3-object-versions-and-metadata-lifecycle` | `5861b92` | not ported | CloudFormation stacks |
| `s3.e2e-sync-buckets-replace-metadata-lifecycle` | `5861b92` | not ported | CloudFormation stacks |
| `s3.e2e-website-deployment` | `4df2823` | ported | `S3/E2eWebsiteDeployment.cs` |
| `s3.empty-and-odd-sized-objects-under-unicode-keys-round-trip-with-md5-etags` | `4df2823` | ported | `S3/EmptyAndOddSizedObjectsUnderUnicodeKeysRoundTripWithMd5Etags.cs` |
| `s3.empty-notification-configuration-stops-event-delivery` | `5861b92` | ported | `S3/EmptyNotificationConfigurationStopsEventDelivery.cs` |
| `s3.encryption-enforcement-reject-unencrypted` | `4df2823` | ported | `S3/EncryptionEnforcementRejectUnencrypted.cs` |
| `s3.enforce-ssl-bucket-policy-round-trips` | `5861b92` | ported | `S3/EnforceSslBucketPolicyRoundTrips.cs` |
| `s3.error-bucket-already-owned` | `4df2823` | ported | `S3/ErrorBucketAlreadyOwned.cs` |
| `s3.error-bucket-not-empty` | `4df2823` | ported | `S3/ErrorBucketNotEmpty.cs` |
| `s3.error-invalid-bucket-name` | `4df2823` | ported | `S3/ErrorInvalidBucketName.cs` |
| `s3.error-no-such-bucket` | `4df2823` | ported | `S3/ErrorNoSuchBucket.cs` |
| `s3.error-no-such-key` | `4df2823` | ported | `S3/ErrorNoSuchKey.cs` |
| `s3.etag-is-md5-for-single-put` | `4df2823` | ported | `S3/EtagIsMd5ForSinglePut.cs` |
| `s3.expected-bucket-owner-mismatch-rejected` | `4df2823` | ported | `S3/ExpectedBucketOwnerMismatchRejected.cs` |
| `s3.folder-marker-object-folds-into-its-own-common-prefix` | `5861b92` | ported | `S3/FolderMarkerObjectFoldsIntoItsOwnCommonPrefix.cs` |
| `s3.forged-continuation-token-rejected` | `5861b92` | ported | `S3/ForgedContinuationTokenRejected.cs` |
| `s3.get-bucket-acl-after-bucket-delete-rejected` | `f50b34c` | ported | `S3/GetBucketAclAfterBucketDeleteRejected.cs` |
| `s3.get-bucket-replication-not-configured-rejected` | `4df2823` | ported | `S3/GetBucketReplicationNotConfiguredRejected.cs` |
| `s3.get-bucket-request-payment-on-directory-bucket-rejected` | `5861b92` | ported | `S3/GetBucketRequestPaymentOnDirectoryBucketRejected.cs` |
| `s3.get-bucket-versioning-unset-fresh` | `4df2823` | ported | `S3/GetBucketVersioningUnsetFresh.cs` |
| `s3.get-bucket-website-not-configured-rejected` | `4df2823` | ported | `S3/GetBucketWebsiteNotConfiguredRejected.cs` |
| `s3.get-glacier-object-without-restore-rejected` | `4df2823` | ported | `S3/GetGlacierObjectWithoutRestoreRejected.cs` |
| `s3.get-object-acl-no-such-key` | `4df2823` | ported | `S3/GetObjectAclNoSuchKey.cs` |
| `s3.get-object-acl-on-a-missing-bucket-rejected-no-such-bucket` | `f50b34c` | ported | `S3/GetObjectAclOnAMissingBucketRejectedNoSuchBucket.cs` |
| `s3.get-object-annotation-nosuchannotation` | `4df2823` | ported | `S3/GetObjectAnnotationNosuchannotation.cs` |
| `s3.get-object-archived-version-rejected-while-sibling-version-reads` | `5861b92` | ported | `S3/GetObjectArchivedVersionRejectedWhileSiblingVersionReads.cs` |
| `s3.get-object-attributes-directory-bucket-non-null-version-id-rejected` | `5861b92` | ported | `S3/GetObjectAttributesDirectoryBucketNonNullVersionIdRejected.cs` |
| `s3.get-object-attributes-invalid-attribute-name-rejected` | `4df2823` | ported | `S3/GetObjectAttributesInvalidAttributeNameRejected.cs` |
| `s3.get-object-attributes-multipart-etag-is-part-md5-composite` | `abd0811` | ported | `S3/GetObjectAttributesMultipartEtagIsPartMd5Composite.cs` |
| `s3.get-object-attributes-no-such-key` | `4df2823` | ported | `S3/GetObjectAttributesNoSuchKey.cs` |
| `s3.get-object-attributes-nosuchkey` | `4df2823` | ported | `S3/GetObjectAttributesNosuchkeyCompact.cs` |
| `s3.get-object-attributes-object-parts-max-parts-pagination-returns-each-part-once` | `abd0811` | ported | `S3/GetObjectAttributesObjectPartsMaxPartsPaginationReturnsEachPartOnce.cs` |
| `s3.get-object-attributes-object-parts-omits-parts-without-an-additional-checksum` | `abd0811` | ported | `S3/GetObjectAttributesObjectPartsOmitsPartsWithoutAnAdditionalChecksum.cs` |
| `s3.get-object-attributes-on-a-permanently-deleted-version-rejected` | `abd0811` | ported | `S3/GetObjectAttributesOnAPermanentlyDeletedVersionRejected.cs` |
| `s3.get-object-attributes-reports-each-crc32c-part-digest-of-a-composite-upload` | `8105249` | ported | `S3/GetObjectAttributesReportsEachCrc32cPartDigestOfACompositeUpload.cs` |
| `s3.get-object-attributes-size-etag` | `4df2823` | ported | `S3/GetObjectAttributesSizeEtag.cs` |
| `s3.get-object-checksum-mode-outside-enum-rejected` | `5861b92` | ported | `S3/GetObjectChecksumModeOutsideEnumRejected.cs` |
| `s3.get-object-invalid-object-state-glacier` | `4df2823` | ported | `S3/GetObjectInvalidObjectStateGlacier.cs` |
| `s3.get-object-invalid-state-archived` | `4df2823` | ported | `S3/GetObjectInvalidStateArchived.cs` |
| `s3.get-object-language-and-encoding-overrides-leave-stored-metadata` | `5861b92` | ported | `S3/GetObjectLanguageAndEncodingOverridesLeaveStoredMetadata.cs` |
| `s3.get-object-legal-hold-of-an-absent-key-rejected-no-such-key` | `f50b34c` | ported | `S3/GetObjectLegalHoldOfAnAbsentKeyRejectedNoSuchKey.cs` |
| `s3.get-object-nonexistent-version-errors` | `4df2823` | ported | `S3/GetObjectNonexistentVersionErrors.cs` |
| `s3.get-object-of-a-missing-key-rejected-with-server-amazons3` | `f50b34c` | ported | `S3/GetObjectOfAMissingKeyRejectedWithServerAmazons3.cs` |
| `s3.get-object-on-a-subdirectory-prefix-rejected` | `5861b92` | ported | `S3/GetObjectOnASubdirectoryPrefixRejected.cs` |
| `s3.get-object-part-number-of-a-noncurrent-multipart-version-serves-its-part` | `8105249` | ported | `S3/GetObjectPartNumberOfANoncurrentMultipartVersionServesItsPart.cs` |
| `s3.get-object-part-number-reads-single-part` | `4df2823` | ported | `S3/GetObjectPartNumberReadsSinglePart.cs` |
| `s3.get-object-part-number-with-checksum-mode-returns-that-parts-own-sha256` | `5861b92` | ported | `S3/GetObjectPartNumberWithChecksumModeReturnsThatPartsOwnSha256.cs` |
| `s3.get-object-rekeyed-glacier-object-still-archived-rejected` | `f50b34c` | not ported | KMS keys |
| `s3.get-object-response-names-amazons3-as-its-server` | `f50b34c` | ported | `S3/GetObjectResponseNamesAmazons3AsItsServer.cs` |
| `s3.get-object-retention-of-a-never-written-key-rejected-no-such-key` | `f50b34c` | ported | `S3/GetObjectRetentionOfANeverWrittenKeyRejectedNoSuchKey.cs` |
| `s3.get-object-torrent` | `4df2823` | ported | `S3/GetObjectTorrent.cs` |
| `s3.get-object-torrent-unsupported-rejected` | `4df2823` | ported | `S3/GetObjectTorrentUnsupportedRejected.cs` |
| `s3.get-part-checksum-returned-only-when-the-range-covers-the-whole-part` | `f50b34c` | ported | `S3/GetPartChecksumReturnedOnlyWhenTheRangeCoversTheWholePart.cs` |
| `s3.get-part-multi-range-and-unparseable-range-rejected` | `f50b34c` | ported | `S3/GetPartMultiRangeAndUnparseableRangeRejected.cs` |
| `s3.get-part-of-a-completed-glacier-upload-rejected` | `8105249` | ported | `S3/GetPartOfACompletedGlacierUploadRejected.cs` |
| `s3.get-part-of-an-sse-c-upload-rejected` | `8105249` | ported | `S3/GetPartOfAnSseCUploadRejected.cs` |
| `s3.get-part-range-starting-at-the-part-length-rejected` | `f50b34c` | ported | `S3/GetPartRangeStartingAtThePartLengthRejected.cs` |
| `s3.get-part-refuses-a-part-number-past-the-completed-object` | `f50b34c` | ported | `S3/GetPartRefusesAPartNumberPastTheCompletedObject.cs` |
| `s3.get-part-refuses-an-upload-completed-with-non-consecutive-part-numbers` | `f50b34c` | ported | `S3/GetPartRefusesAnUploadCompletedWithNonConsecutivePartNumbers.cs` |
| `s3.get-part-reports-the-storage-class-an-open-upload-started-with` | `f50b34c` | ported | `S3/GetPartReportsTheStorageClassAnOpenUploadStartedWith.cs` |
| `s3.get-part-returns-each-part-of-a-completed-upload-byte-for-byte` | `f50b34c` | ported | `S3/GetPartReturnsEachPartOfACompletedUploadByteForByte.cs` |
| `s3.get-part-serves-a-noncurrent-version-until-that-version-is-deleted` | `8105249` | ported | `S3/GetPartServesANoncurrentVersionUntilThatVersionIsDeleted.cs` |
| `s3.get-part-serves-the-latest-upload-of-a-part-while-the-upload-is-open` | `f50b34c` | ported | `S3/GetPartServesTheLatestUploadOfAPartWhileTheUploadIsOpen.cs` |
| `s3.get-part-serves-the-part-behind-a-delete-marker` | `8105249` | ported | `S3/GetPartServesThePartBehindADeleteMarker.cs` |
| `s3.get-part-suffix-and-overlong-ranges-stop-at-the-part-boundary` | `f50b34c` | ported | `S3/GetPartSuffixAndOverlongRangesStopAtThePartBoundary.cs` |
| `s3.get-part-with-two-byte-ranges-rejected` | `f50b34c` | ported | `S3/GetPartWithTwoByteRangesRejected.cs` |
| `s3.glacier-expedited-restore-serves-the-archived-bytes` | `5861b92` | known gap: EmulatorBudget | `S3/GlacierExpeditedRestoreServesTheArchivedBytes.cs` |
| `s3.global-namespace-name-owned-in-one-region-rejected-from-another` | `5861b92` | ported | `S3/GlobalNamespaceNameOwnedInOneRegionRejectedFromAnother.cs` |
| `s3.gzip-object-etag-and-copy-metadata-directive-content-encoding` | `abd0811` | ported | `S3/GzipObjectEtagAndCopyMetadataDirectiveContentEncoding.cs` |
| `s3.head-bucket-and-get-object-scoped-to-another-region-rejected` | `f50b34c` | ported | `S3/HeadBucketAndGetObjectScopedToAnotherRegionRejected.cs` |
| `s3.head-object-etag-is-the-quoted-body-md5-and-drives-conditional-reads` | `f50b34c` | ported | `S3/HeadObjectEtagIsTheQuotedBodyMd5AndDrivesConditionalReads.cs` |
| `s3.head-object-if-modified-since-answers-304-until-the-object-is-rewritten` | `5861b92` | ported | `S3/HeadObjectIfModifiedSinceAnswers304UntilTheObjectIsRewritten.cs` |
| `s3.head-object-metadata` | `4df2823` | ported | `S3/HeadObjectMetadata.cs` |
| `s3.head-object-missing-key-answers-forbidden-without-list-bucket-rejected` | `5861b92` | ported | `S3/HeadObjectMissingKeyAnswersForbiddenWithoutListBucketRejected.cs` |
| `s3.head-object-of-a-key-with-only-an-open-multipart-upload-rejected` | `8105249` | ported | `S3/HeadObjectOfAKeyWithOnlyAnOpenMultipartUploadRejected.cs` |
| `s3.head-object-on-delete-marker-rejected` | `4df2823` | ported | `S3/HeadObjectOnDeleteMarkerRejected.cs` |
| `s3.head-object-response-names-amazons3-as-its-server` | `f50b34c` | ported | `S3/HeadObjectResponseNamesAmazons3AsItsServer.cs` |
| `s3.identity-policy-s3-prefix-condition-scopes-listbucket-and-getobject-to-a-home-prefix` | `4df2823` | ported | `S3/IdentityPolicyS3PrefixConditionScopesListbucketAndGetobjectToAHomePrefix.cs` |
| `s3.if-match-failure` | `4df2823` | ported | `S3/IfMatchFailure.cs` |
| `s3.if-match-success` | `4df2823` | ported | `S3/IfMatchSuccess.cs` |
| `s3.if-modified-since` | `4df2823` | ported | `S3/IfModifiedSince.cs` |
| `s3.if-none-match` | `4df2823` | ported | `S3/IfNoneMatch.cs` |
| `s3.inactive-access-key-is-refused` | `5861b92` | ported | `S3/InactiveAccessKeyIsRefused.cs` |
| `s3.inline-tagging-decodes-each-url-encoded-pair-into-one-tag` | `f50b34c` | ported | `S3/InlineTaggingDecodesEachUrlEncodedPairIntoOneTag.cs` |
| `s3.intelligent-tiering-and-filter-empty-tag-key-rejected` | `5861b92` | ported | `S3/IntelligentTieringAndFilterEmptyTagKeyRejected.cs` |
| `s3.intelligent-tiering-unknown-access-tier-rejected-and-not-stored` | `5861b92` | ported | `S3/IntelligentTieringUnknownAccessTierRejectedAndNotStored.cs` |
| `s3.last-modified-whole-second-precision-agrees-and-advances` | `abd0811` | ported | `S3/LastModifiedWholeSecondPrecisionAgreesAndAdvances.cs` |
| `s3.legal-hold-put-with-a-sha256-of-another-document-rejected` | `8105249` | ported | `S3/LegalHoldPutWithASha256OfAnotherDocumentRejected.cs` |
| `s3.legal-hold-read-through-a-delete-marker-rejected` | `f50b34c` | ported | `S3/LegalHoldReadThroughADeleteMarkerRejected.cs` |
| `s3.legal-hold-set-at-upload-stays-on-its-own-version` | `5861b92` | ported | `S3/LegalHoldSetAtUploadStaysOnItsOwnVersion.cs` |
| `s3.lifecycle-abort-incomplete-multipart` | `4df2823` | ported | `S3/LifecycleAbortIncompleteMultipart.cs` |
| `s3.lifecycle-abort-incomplete-multipart-invalid-days-rejected` | `4df2823` | ported | `S3/LifecycleAbortIncompleteMultipartInvalidDaysRejected.cs` |
| `s3.lifecycle-action-without-a-date-or-days-rejected` | `5861b92` | ported | `S3/LifecycleActionWithoutADateOrDaysRejected.cs` |
| `s3.lifecycle-and-filter-expiration-needs-prefix-every-tag-and-size-range` | `5861b92` | ported | `S3/LifecycleAndFilterExpirationNeedsPrefixEveryTagAndSizeRange.cs` |
| `s3.lifecycle-and-filter-with-two-prefix-elements-rejected` | `5861b92` | ported | `S3/LifecycleAndFilterWithTwoPrefixElementsRejected.cs` |
| `s3.lifecycle-and-filter-with-two-prefixes-rejected` | `5861b92` | ported | `S3/LifecycleAndFilterWithTwoPrefixesRejected.cs` |
| `s3.lifecycle-and-prefix-with-size-range-stamps-only-objects-meeting-all-three` | `5861b92` | ported | `S3/LifecycleAndPrefixWithSizeRangeStampsOnlyObjectsMeetingAllThree.cs` |
| `s3.lifecycle-and-tags-filter-matches-objects-with-extra-tags` | `5861b92` | ported | `S3/LifecycleAndTagsFilterMatchesObjectsWithExtraTags.cs` |
| `s3.lifecycle-configuration-put-on-a-missing-bucket-rejected` | `f50b34c` | ported | `S3/LifecycleConfigurationPutOnAMissingBucketRejected.cs` |
| `s3.lifecycle-empty-rule-list-rejected-and-live-rule-keeps-applying` | `5861b92` | ported | `S3/LifecycleEmptyRuleListRejectedAndLiveRuleKeepsApplying.cs` |
| `s3.lifecycle-expiration-date-not-in-iso-8601-form-rejected` | `5861b92` | ported | `S3/LifecycleExpirationDateNotInIso8601FormRejected.cs` |
| `s3.lifecycle-expiration-date-not-iso8601-rejected` | `5861b92` | ported | `S3/LifecycleExpirationDateNotIso8601Rejected.cs` |
| `s3.lifecycle-expiration-days-with-expired-delete-marker-rejected` | `5861b92` | ported | `S3/LifecycleExpirationDaysWithExpiredDeleteMarkerRejected.cs` |
| `s3.lifecycle-expiration-empty-days-element-rejected` | `8105249` | ported | `S3/LifecycleExpirationEmptyDaysElementRejected.cs` |
| `s3.lifecycle-expiration-naming-both-date-and-days-rejected` | `5861b92` | ported | `S3/LifecycleExpirationNamingBothDateAndDaysRejected.cs` |
| `s3.lifecycle-expiration-not-after-last-transition-in-one-rule-rejected` | `5861b92` | ported | `S3/LifecycleExpirationNotAfterLastTransitionInOneRuleRejected.cs` |
| `s3.lifecycle-expiration-ttl` | `4df2823` | ported | `S3/LifecycleExpirationTtl.cs` |
| `s3.lifecycle-filter-prefix-beside-object-size-rejected-until-wrapped-in-and` | `5861b92` | ported | `S3/LifecycleFilterPrefixBesideObjectSizeRejectedUntilWrappedInAnd.cs` |
| `s3.lifecycle-filter-with-two-bare-prefix-elements-rejected` | `5861b92` | ported | `S3/LifecycleFilterWithTwoBarePrefixElementsRejected.cs` |
| `s3.lifecycle-filter-with-two-bare-tags-rejected-while-and-wrapped-tags-apply` | `5861b92` | ported | `S3/LifecycleFilterWithTwoBareTagsRejectedWhileAndWrappedTagsApply.cs` |
| `s3.lifecycle-filter-with-two-tags-outside-and-rejected` | `5861b92` | ported | `S3/LifecycleFilterWithTwoTagsOutsideAndRejected.cs` |
| `s3.lifecycle-intelligent-tiering-after-glacier-ir-rejected` | `5861b92` | ported | `S3/LifecycleIntelligentTieringAfterGlacierIrRejected.cs` |
| `s3.lifecycle-intelligent-tiering-after-one-zone-ia-rejected` | `5861b92` | ported | `S3/LifecycleIntelligentTieringAfterOneZoneIaRejected.cs` |
| `s3.lifecycle-newer-noncurrent-versions-outside-1-to-100-rejected` | `5861b92` | ported | `S3/LifecycleNewerNoncurrentVersionsOutside1To100Rejected.cs` |
| `s3.lifecycle-newer-noncurrent-versions-without-a-filter-rejected` | `5861b92` | ported | `S3/LifecycleNewerNoncurrentVersionsWithoutAFilterRejected.cs` |
| `s3.lifecycle-noncurrent-expiration-keeping-101-newer-versions-rejected` | `5861b92` | ported | `S3/LifecycleNoncurrentExpirationKeeping101NewerVersionsRejected.cs` |
| `s3.lifecycle-noncurrent-intelligent-tiering-after-one-zone-ia-rejected` | `5861b92` | ported | `S3/LifecycleNoncurrentIntelligentTieringAfterOneZoneIaRejected.cs` |
| `s3.lifecycle-noncurrent-transition-accepts-zero-days-unlike-noncurrent-expiration` | `5861b92` | ported | `S3/LifecycleNoncurrentTransitionAcceptsZeroDaysUnlikeNoncurrentExpiration.cs` |
| `s3.lifecycle-noncurrent-transition-keeping-101-newer-versions-rejected` | `5861b92` | ported | `S3/LifecycleNoncurrentTransitionKeeping101NewerVersionsRejected.cs` |
| `s3.lifecycle-noncurrent-transition-out-of-deep-archive-rejected` | `5861b92` | ported | `S3/LifecycleNoncurrentTransitionOutOfDeepArchiveRejected.cs` |
| `s3.lifecycle-object-size-range-excludes-both-bounds` | `5861b92` | ported | `S3/LifecycleObjectSizeRangeExcludesBothBounds.cs` |
| `s3.lifecycle-partial-prefix-without-slash-stamps-every-key-starting-with-it` | `5861b92` | ported | `S3/LifecyclePartialPrefixWithoutSlashStampsEveryKeyStartingWithIt.cs` |
| `s3.lifecycle-prefix-rules-stamp-expiration-only-on-their-own-prefix` | `5861b92` | ported | `S3/LifecyclePrefixRulesStampExpirationOnlyOnTheirOwnPrefix.cs` |
| `s3.lifecycle-rule-delete` | `4df2823` | ported | `S3/LifecycleRuleDelete.cs` |
| `s3.lifecycle-rule-ids-differing-only-in-case-are-distinct` | `5861b92` | ported | `S3/LifecycleRuleIdsDifferingOnlyInCaseAreDistinct.cs` |
| `s3.lifecycle-rule-prefix-over-1024-bytes-rejected-keeps-prior-rules` | `5861b92` | ported | `S3/LifecycleRulePrefixOver1024BytesRejectedKeepsPriorRules.cs` |
| `s3.lifecycle-rule-roundtrip` | `4df2823` | ported | `S3/LifecycleRuleRoundtrip.cs` |
| `s3.lifecycle-rule-with-neither-prefix-nor-filter` | `5861b92` | ported | `S3/LifecycleRuleWithNeitherPrefixNorFilter.cs` |
| `s3.lifecycle-rule-with-two-transitions-and-expiration-stamps-matching-objects` | `5861b92` | ported | `S3/LifecycleRuleWithTwoTransitionsAndExpirationStampsMatchingObjects.cs` |
| `s3.lifecycle-single-tag-filter-with-abort-multipart-rejected` | `5861b92` | ported | `S3/LifecycleSingleTagFilterWithAbortMultipartRejected.cs` |
| `s3.lifecycle-size-filter-bounds-exclude-objects-of-exactly-either-size` | `5861b92` | ported | `S3/LifecycleSizeFilterBoundsExcludeObjectsOfExactlyEitherSize.cs` |
| `s3.lifecycle-size-filter-with-abort-incomplete-upload-rejected` | `5861b92` | ported | `S3/LifecycleSizeFilterWithAbortIncompleteUploadRejected.cs` |
| `s3.lifecycle-size-filter-with-expired-delete-marker-rejected` | `5861b92` | ported | `S3/LifecycleSizeFilterWithExpiredDeleteMarkerRejected.cs` |
| `s3.lifecycle-slash-prefix-stamps-expiration-only-on-keys-beginning-with-it` | `5861b92` | ported | `S3/LifecycleSlashPrefixStampsExpirationOnlyOnKeysBeginningWithIt.cs` |
| `s3.lifecycle-standard-ia-after-intelligent-tiering-rejected` | `5861b92` | ported | `S3/LifecycleStandardIaAfterIntelligentTieringRejected.cs` |
| `s3.lifecycle-tag-filter-matches-tag-key-and-value-case-sensitively` | `5861b92` | ported | `S3/LifecycleTagFilterMatchesTagKeyAndValueCaseSensitively.cs` |
| `s3.lifecycle-tag-filter-stamps-only-an-exact-key-and-value-match` | `5861b92` | ported | `S3/LifecycleTagFilterStampsOnlyAnExactKeyAndValueMatch.cs` |
| `s3.lifecycle-tag-filter-without-value-rejected` | `5861b92` | ported | `S3/LifecycleTagFilterWithoutValueRejected.cs` |
| `s3.lifecycle-transition-minimum-size-256k-rejected` | `5861b92` | ported | `S3/LifecycleTransitionMinimumSize256kRejected.cs` |
| `s3.lifecycle-transition-out-of-deep-archive-rejected` | `5861b92` | ported | `S3/LifecycleTransitionOutOfDeepArchiveRejected.cs` |
| `s3.lifecycle-transition-server-side` | `4df2823` | ported | `S3/LifecycleTransitionServerSide.cs` |
| `s3.lifecycle-transition-without-storage-class-rejected` | `5861b92` | ported | `S3/LifecycleTransitionWithoutStorageClassRejected.cs` |
| `s3.list-directory-buckets-isolation` | `abd0811` | ported | `S3/ListDirectoryBucketsIsolation.cs` |
| `s3.list-directory-buckets-rejects-regular-bucket-ops` | `abd0811` | ported | `S3/ListDirectoryBucketsRejectsRegularBucketOps.cs` |
| `s3.list-multipart-uploads-directory-bucket-without-its-zone-suffix-rejected` | `5861b92` | ported | `S3/ListMultipartUploadsDirectoryBucketWithoutItsZoneSuffixRejected.cs` |
| `s3.list-multipart-uploads-key-marker-alone-skips-its-key-and-lone-upload-id-marker-is-ignored` | `f50b34c` | ported | `S3/ListMultipartUploadsKeyMarkerAloneSkipsItsKeyAndLoneUploadIdMarkerIsIgnored.cs` |
| `s3.list-multipart-uploads-negative-max-uploads-rejected` | `5861b92` | ported | `S3/ListMultipartUploadsNegativeMaxUploadsRejected.cs` |
| `s3.list-multipart-uploads-paginates-and-groups-common-prefixes` | `4df2823` | ported | `S3/ListMultipartUploadsPaginatesAndGroupsCommonPrefixes.cs` |
| `s3.list-multipart-uploads-unissued-upload-id-marker-rejected` | `f50b34c` | ported | `S3/ListMultipartUploadsUnissuedUploadIdMarkerRejected.cs` |
| `s3.list-multipart-uploads-unsupported-encoding-type-rejected` | `5861b92` | ported | `S3/ListMultipartUploadsUnsupportedEncodingTypeRejected.cs` |
| `s3.list-multipart-uploads-unterminated-prefix-on-directory-bucket-rejected` | `5861b92` | ported | `S3/ListMultipartUploadsUnterminatedPrefixOnDirectoryBucketRejected.cs` |
| `s3.list-object-annotations-invalid-prefix` | `4df2823` | ported | `S3/ListObjectAnnotationsInvalidPrefix.cs` |
| `s3.list-object-annotations-max-annotation-results-over-one-thousand-rejected` | `abd0811` | ported | `S3/ListObjectAnnotationsMaxAnnotationResultsOverOneThousandRejected.cs` |
| `s3.list-object-annotations-max-annotation-results-pagination-returns-each-once` | `abd0811` | ported | `S3/ListObjectAnnotationsMaxAnnotationResultsPaginationReturnsEachOnce.cs` |
| `s3.list-object-annotations-unissued-continuation-token-rejected` | `5861b92` | ported | `S3/ListObjectAnnotationsUnissuedContinuationTokenRejected.cs` |
| `s3.list-object-versions` | `4df2823` | ported | `S3/ListObjectVersions.cs` |
| `s3.list-object-versions-pages-one-key-written-more-than-one-thousand-times` | `4df2823` | ported | `S3/ListObjectVersionsPagesOneKeyWrittenMoreThanOneThousandTimes.cs` |
| `s3.list-object-versions-pagination-markers` | `4df2823` | ported | `S3/ListObjectVersionsPaginationMarkers.cs` |
| `s3.list-object-versions-unsupported-encoding-type-rejected` | `5861b92` | ported | `S3/ListObjectVersionsUnsupportedEncodingTypeRejected.cs` |
| `s3.list-object-versions-url-encoding-type-encodes-keys-markers-and-delete-markers` | `5861b92` | ported | `S3/ListObjectVersionsUrlEncodingTypeEncodesKeysMarkersAndDeleteMarkers.cs` |
| `s3.list-objects-delimiter-rolls-up-to-the-first-occurrence` | `5861b92` | ported | `S3/ListObjectsDelimiterRollsUpToTheFirstOccurrence.cs` |
| `s3.list-objects-nosuchbucket` | `4df2823` | ported | `S3/ListObjectsNosuchbucket.cs` |
| `s3.list-objects-url-encoding-type-encodes-keys-prefixes-and-markers` | `5861b92` | ported | `S3/ListObjectsUrlEncodingTypeEncodesKeysPrefixesAndMarkers.cs` |
| `s3.list-objects-v1-basic-listing` | `4df2823` | ported | `S3/ListObjectsV1BasicListing.cs` |
| `s3.list-objects-v1-delimiter-pages-with-next-marker` | `5861b92` | ported | `S3/ListObjectsV1DelimiterPagesWithNextMarker.cs` |
| `s3.list-objects-v1-marker-pagination` | `4df2823` | ported | `S3/ListObjectsV1MarkerPagination.cs` |
| `s3.list-objects-v1-multichar-delimiter-under-prefix-returns-undelimited-keys-directly` | `5861b92` | ported | `S3/ListObjectsV1MulticharDelimiterUnderPrefixReturnsUndelimitedKeysDirectly.cs` |
| `s3.list-objects-v1-names-the-checksum-algorithm-each-object-was-written-with` | `5861b92` | ported | `S3/ListObjectsV1NamesTheChecksumAlgorithmEachObjectWasWrittenWith.cs` |
| `s3.list-objects-v2-basic` | `4df2823` | ported | `S3/ListObjectsV2Basic.cs` |
| `s3.list-objects-v2-byte-order-and-delimiter-paging` | `4df2823` | ported | `S3/ListObjectsV2ByteOrderAndDelimiterPaging.cs` |
| `s3.list-objects-v2-default-page-holds-one-thousand-keys-of-a-larger-bucket` | `4df2823` | ported | `S3/ListObjectsV2DefaultPageHoldsOneThousandKeysOfALargerBucket.cs` |
| `s3.list-objects-v2-delimiter` | `4df2823` | ported | `S3/ListObjectsV2Delimiter.cs` |
| `s3.list-objects-v2-is-exact-on-the-first-read-after-a-bulk-delete` | `4df2823` | ported | `S3/ListObjectsV2IsExactOnTheFirstReadAfterABulkDelete.cs` |
| `s3.list-objects-v2-prefix` | `4df2823` | ported | `S3/ListObjectsV2Prefix.cs` |
| `s3.list-parts-max-parts-pagination-returns-each-part-once` | `4df2823` | ported | `S3/ListPartsMaxPartsPaginationReturnsEachPartOnce.cs` |
| `s3.list-parts-orders-a-later-lower-numbered-part-first-and-shows-its-overwrite` | `5861b92` | ported | `S3/ListPartsOrdersALaterLowerNumberedPartFirstAndShowsItsOverwrite.cs` |
| `s3.list-parts-rejects-a-non-numeric-part-number-marker` | `5861b92` | ported | `S3/ListPartsRejectsANonNumericPartNumberMarker.cs` |
| `s3.listing-a-deleted-bucket-rejected-nosuchbucket` | `5861b92` | ported | `S3/ListingADeletedBucketRejectedNosuchbucket.cs` |
| `s3.max-keys-counts-common-prefixes-and-pages-them` | `5861b92` | ported | `S3/MaxKeysCountsCommonPrefixesAndPagesThem.cs` |
| `s3.mbes-cli-jmespath-purge-matches-the-sdk-purge` | `5861b92` | ported | `S3/MbesCliJmespathPurgeMatchesTheSdkPurge.cs` |
| `s3.mbes-delete-bucket-with-only-noncurrent-history-rejected` | `5861b92` | ported | `S3/MbesDeleteBucketWithOnlyNoncurrentHistoryRejected.cs` |
| `s3.mbes-delete-objects-caps-a-batch-at-one-thousand-keys` | `5861b92` | ported | `S3/MbesDeleteObjectsCapsABatchAtOneThousandKeys.cs` |
| `s3.mbes-delete-objects-rejects-an-empty-batch` | `5861b92` | ported | `S3/MbesDeleteObjectsRejectsAnEmptyBatch.cs` |
| `s3.mbes-delete-objects-reports-an-unknown-version-id-per-key` | `5861b92` | ported | `S3/MbesDeleteObjectsReportsAnUnknownVersionIdPerKey.cs` |
| `s3.mbes-deleting-a-delete-marker-restores-the-previous-version` | `5861b92` | ported | `S3/MbesDeletingADeleteMarkerRestoresThePreviousVersion.cs` |
| `s3.mbes-deleting-the-latest-version-promotes-the-previous-one` | `5861b92` | ported | `S3/MbesDeletingTheLatestVersionPromotesThePreviousOne.cs` |
| `s3.mbes-get-on-a-delete-marker-version-is-method-not-allowed` | `5861b92` | ported | `S3/MbesGetOnADeleteMarkerVersionIsMethodNotAllowed.cs` |
| `s3.mbes-max-keys-one-walks-versions-newest-first-per-key` | `5861b92` | ported | `S3/MbesMaxKeysOneWalksVersionsNewestFirstPerKey.cs` |
| `s3.mbes-never-versioned-bucket-omits-the-versioning-status` | `5861b92` | ported | `S3/MbesNeverVersionedBucketOmitsTheVersioningStatus.cs` |
| `s3.mbes-plain-delete-hides-keys-but-keeps-version-history` | `5861b92` | ported | `S3/MbesPlainDeleteHidesKeysButKeepsVersionHistory.cs` |
| `s3.mbes-pre-versioning-object-is-purged-by-the-null-version-id` | `5861b92` | ported | `S3/MbesPreVersioningObjectIsPurgedByTheNullVersionId.cs` |
| `s3.mbes-reset-converges-to-the-same-keys-with-fresh-version-ids` | `5861b92` | ported | `S3/MbesResetConvergesToTheSameKeysWithFreshVersionIds.cs` |
| `s3.mbes-seeded-service-bucket-holds-two-current-versions` | `5861b92` | ported | `S3/MbesSeededServiceBucketHoldsTwoCurrentVersions.cs` |
| `s3.mbes-version-id-marker-without-key-marker-rejected` | `5861b92` | ported | `S3/MbesVersionIdMarkerWithoutKeyMarkerRejected.cs` |
| `s3.mbes-version-purge-loop-leaves-no-versions-or-markers` | `5861b92` | ported | `S3/MbesVersionPurgeLoopLeavesNoVersionsOrMarkers.cs` |
| `s3.mbes-versioning-status-disabled-is-rejected` | `5861b92` | ported | `S3/MbesVersioningStatusDisabledIsRejected.cs` |
| `s3.mbes-versionless-delete-of-a-missing-key-still-writes-a-marker` | `5861b92` | ported | `S3/MbesVersionlessDeleteOfAMissingKeyStillWritesAMarker.cs` |
| `s3.md5-part-copy-upload-completion-naming-another-md5-rejected` | `8105249` | ported | `S3/Md5PartCopyUploadCompletionNamingAnotherMd5Rejected.cs` |
| `s3.metadata-annotation-table-enable-without-role-rejected` | `5861b92` | ported | `S3/MetadataAnnotationTableEnableWithoutRoleRejected.cs` |
| `s3.metadata-annotation-table-update-unknown-state-rejected` | `5861b92` | ported | `S3/MetadataAnnotationTableUpdateUnknownStateRejected.cs` |
| `s3.metadata-configuration-journal-result-carries-no-configuration-state` | `5861b92` | not ported | S3 Tables |
| `s3.metadata-configuration-unlisted-checksum-algorithm-hint-ignored` | `5861b92` | ported | `S3/MetadataConfigurationUnlistedChecksumAlgorithmHintIgnored.cs` |
| `s3.metadata-directive-condition-denies-replace-copies-rejected` | `8105249` | ported | `S3/MetadataDirectiveConditionDeniesReplaceCopiesRejected.cs` |
| `s3.metadata-inventory-table-enabled-without-encryption-is-sse-s3` | `5861b92` | not ported | S3 Tables |
| `s3.metadata-inventory-table-state-outside-enabled-disabled-rejected` | `5861b92` | ported | `S3/MetadataInventoryTableStateOutsideEnabledDisabledRejected.cs` |
| `s3.metadata-journal-expiration-disabled-with-days-rejected` | `5861b92` | ported | `S3/MetadataJournalExpirationDisabledWithDaysRejected.cs` |
| `s3.metadata-journal-expiration-enabled-without-days-rejected` | `5861b92` | ported | `S3/MetadataJournalExpirationEnabledWithoutDaysRejected.cs` |
| `s3.metadata-journal-table-defaults-to-sse-s3` | `5861b92` | not ported | S3 Tables |
| `s3.metadata-journal-table-lives-in-the-managed-table-bucket-namespace` | `5861b92` | not ported | S3 Tables |
| `s3.metadata-table-configuration-create-active-status` | `4df2823` | ported | `S3/MetadataTableConfigurationCreateActiveStatus.cs` |
| `s3.metadata-table-configuration-delete-removes-table` | `4df2823` | ported | `S3/MetadataTableConfigurationDeleteRemovesTable.cs` |
| `s3.metadata-table-configuration-duplicate-create-rejected` | `4df2823` | ported | `S3/MetadataTableConfigurationDuplicateCreateRejected.cs` |
| `s3.metadata-table-configuration-get-without-create-rejected` | `4df2823` | ported | `S3/MetadataTableConfigurationGetWithoutCreateRejected.cs` |
| `s3.metadata-table-configuration-invalid-schema-rejected` | `4df2823` | ported | `S3/MetadataTableConfigurationInvalidSchemaRejected.cs` |
| `s3.metadata-table-server-managed-updates` | `4df2823` | ported | `S3/MetadataTableServerManagedUpdates.cs` |
| `s3.metadata-table-v1-calls-on-a-v2-configuration-rejected` | `5861b92` | not ported | S3 Tables |
| `s3.move-prefix-within-bucket-leaves-source-empty` | `5861b92` | ported | `S3/MovePrefixWithinBucketLeavesSourceEmpty.cs` |
| `s3.multipart-abort` | `4df2823` | ported | `S3/MultipartAbort.cs` |
| `s3.multipart-abort-no-such-upload-rejected` | `4df2823` | ported | `S3/MultipartAbortNoSuchUploadRejected.cs` |
| `s3.multipart-bucket-key-header-overrides-the-bucket-default-both-ways` | `5861b92` | ported | `S3/MultipartBucketKeyHeaderOverridesTheBucketDefaultBothWays.cs` |
| `s3.multipart-complete-checksum-type-mismatched-from-create-rejected` | `abd0811` | ported | `S3/MultipartCompleteChecksumTypeMismatchedFromCreateRejected.cs` |
| `s3.multipart-complete-full-object-against-default-composite-upload-rejected` | `abd0811` | ported | `S3/MultipartCompleteFullObjectAgainstDefaultCompositeUploadRejected.cs` |
| `s3.multipart-complete-invalid-part-etag-rejected` | `4df2823` | ported | `S3/MultipartCompleteInvalidPartEtagRejected.cs` |
| `s3.multipart-complete-out-of-order-rejected` | `4df2823` | ported | `S3/MultipartCompleteOutOfOrderRejected.cs` |
| `s3.multipart-complete-part-ordering-enforced` | `4df2823` | ported | `S3/MultipartCompletePartOrderingEnforced.cs` |
| `s3.multipart-complete-part-too-small-rejected` | `4df2823` | ported | `S3/MultipartCompletePartTooSmallRejected.cs` |
| `s3.multipart-encryption-context-with-a-non-string-value-rejected` | `5861b92` | ported | `S3/MultipartEncryptionContextWithANonStringValueRejected.cs` |
| `s3.multipart-etag-format` | `4df2823` | ported | `S3/MultipartEtagFormat.cs` |
| `s3.multipart-list-parts` | `4df2823` | ported | `S3/MultipartListParts.cs` |
| `s3.multipart-list-parts-after-abort-rejected` | `4df2823` | ported | `S3/MultipartListPartsAfterAbortRejected.cs` |
| `s3.multipart-list-uploads-then-abort-nonexistent` | `4df2823` | ported | `S3/MultipartListUploadsThenAbortNonexistent.cs` |
| `s3.multipart-md5-part-digests-compose-the-object-checksum` | `5861b92` | ported | `S3/MultipartMd5PartDigestsComposeTheObjectChecksum.cs` |
| `s3.multipart-object-carries-only-the-metadata-named-at-initiation` | `5861b92` | ported | `S3/MultipartObjectCarriesOnlyTheMetadataNamedAtInitiation.cs` |
| `s3.multipart-part-number-ordering` | `4df2823` | ported | `S3/MultipartPartNumberOrdering.cs` |
| `s3.multipart-sha512-part-digests-compose-the-object-checksum` | `5861b92` | ported | `S3/MultipartSha512PartDigestsComposeTheObjectChecksum.cs` |
| `s3.multipart-upload-and-presigned-get-round-trip` | `4df2823` | ported | `S3/MultipartUploadAndPresignedGetRoundTrip.cs` |
| `s3.multipart-upload-carries-its-initiation-metadata-onto-the-completed-object` | `5861b92` | ported | `S3/MultipartUploadCarriesItsInitiationMetadataOntoTheCompletedObject.cs` |
| `s3.multipart-upload-complete` | `4df2823` | ported | `S3/MultipartUploadComplete.cs` |
| `s3.multipart-upload-complete-wrong-part-order-rejected` | `4df2823` | ported | `S3/MultipartUploadCompleteWrongPartOrderRejected.cs` |
| `s3.multipart-upload-concurrent-part-overwrite` | `4df2823` | ported | `S3/MultipartUploadConcurrentPartOverwrite.cs` |
| `s3.multipart-upload-event-hold-carries-to-the-completed-object` | `8105249` | ported | `S3/MultipartUploadEventHoldCarriesToTheCompletedObject.cs` |
| `s3.multipart-upload-event-hold-without-a-mode-rejected` | `8105249` | ported | `S3/MultipartUploadEventHoldWithoutAModeRejected.cs` |
| `s3.multipart-upload-legal-hold-header-without-object-lock-rejected` | `5861b92` | ported | `S3/MultipartUploadLegalHoldHeaderWithoutObjectLockRejected.cs` |
| `s3.multipart-upload-part-invalid-number-rejected` | `4df2823` | ported | `S3/MultipartUploadPartInvalidNumberRejected.cs` |
| `s3.multipart-upload-under-rsa-kms-key-rejected-at-create` | `f50b34c` | not ported | KMS keys |
| `s3.multipart-upload-visible-in-list-until-complete` | `4df2823` | ported | `S3/MultipartUploadVisibleInListUntilComplete.cs` |
| `s3.multipart-upload-with-sparse-part-numbers-uploaded-in-reverse-round-trips` | `4df2823` | ported | `S3/MultipartUploadWithSparsePartNumbersUploadedInReverseRoundTrips.cs` |
| `s3.noncurrent-expiration-on-unversioned-bucket-reads-back-unchanged-after-versioning-changes` | `5861b92` | ported | `S3/NoncurrentExpirationOnUnversionedBucketReadsBackUnchangedAfterVersioningChanges.cs` |
| `s3.notification-fifo-destination-rejected` | `4df2823` | ported | `S3/NotificationFifoDestinationRejected.cs` |
| `s3.notification-filter-non-matching-key-not-delivered` | `4df2823` | ported | `S3/NotificationFilterNonMatchingKeyNotDelivered.cs` |
| `s3.notification-filter-rules-round-trip-special-characters-then-are-replaced-whole` | `abd0811` | ported | `S3/NotificationFilterRulesRoundTripSpecialCharactersThenAreReplacedWhole.cs` |
| `s3.notification-invalid-destination-rejected` | `4df2823` | ported | `S3/NotificationInvalidDestinationRejected.cs` |
| `s3.notification-nested-suffixes-under-one-prefix-rejected` | `5861b92` | ported | `S3/NotificationNestedSuffixesUnderOnePrefixRejected.cs` |
| `s3.notification-overlapping-prefixes-route-by-disjoint-suffix` | `5861b92` | ported | `S3/NotificationOverlappingPrefixesRouteByDisjointSuffix.cs` |
| `s3.notification-queue-destination-given-a-queue-url-rejected` | `5861b92` | ported | `S3/NotificationQueueDestinationGivenAQueueUrlRejected.cs` |
| `s3.notification-same-event-to-queue-and-topic-rejected` | `5861b92` | ported | `S3/NotificationSameEventToQueueAndTopicRejected.cs` |
| `s3.notification-same-prefix-for-nested-event-types-rejected` | `5861b92` | ported | `S3/NotificationSamePrefixForNestedEventTypesRejected.cs` |
| `s3.notification-same-prefix-split-by-event-type-routes-each-event-to-its-own-configuration` | `5861b92` | ported | `S3/NotificationSamePrefixSplitByEventTypeRoutesEachEventToItsOwnConfiguration.cs` |
| `s3.notification-sqs-test-event-format` | `4df2823` | ported | `S3/NotificationSqsTestEventFormat.cs` |
| `s3.notification-suffix-that-ends-another-suffix-rejected` | `5861b92` | ported | `S3/NotificationSuffixThatEndsAnotherSuffixRejected.cs` |
| `s3.notification-to-sqs` | `4df2823` | ported | `S3/NotificationToSqs.cs` |
| `s3.object-acl-canned-roundtrip` | `4df2823` | ported | `S3/ObjectAclCannedRoundtrip.cs` |
| `s3.object-acl-lifecycle-nonexistent-key` | `4df2823` | ported | `S3/ObjectAclLifecycleNonexistentKey.cs` |
| `s3.object-acl-lifecycle-nosuchkey` | `4df2823` | ported | `S3/ObjectAclLifecycleNosuchkey.cs` |
| `s3.object-acl-on-noncurrent-version-leaves-current-version-alone` | `5861b92` | ported | `S3/ObjectAclOnNoncurrentVersionLeavesCurrentVersionAlone.cs` |
| `s3.object-acl-put-on-delete-marker-version-rejected` | `5861b92` | ported | `S3/ObjectAclPutOnDeleteMarkerVersionRejected.cs` |
| `s3.object-acl-put-on-removed-version-rejected` | `5861b92` | ported | `S3/ObjectAclPutOnRemovedVersionRejected.cs` |
| `s3.object-acl-set-on-one-version-leaves-sibling-versions-unchanged` | `5861b92` | ported | `S3/ObjectAclSetOnOneVersionLeavesSiblingVersionsUnchanged.cs` |
| `s3.object-acl-with-101-grants-rejected-and-100-kept` | `5861b92` | ported | `S3/ObjectAclWith101GrantsRejectedAnd100Kept.cs` |
| `s3.object-annotation-crud-lifecycle` | `4df2823` | ported | `S3/ObjectAnnotationCrudLifecycle.cs` |
| `s3.object-annotation-empty-payload-rejected` | `5861b92` | ported | `S3/ObjectAnnotationEmptyPayloadRejected.cs` |
| `s3.object-annotation-full-crud-lifecycle` | `4df2823` | ported | `S3/ObjectAnnotationFullCrudLifecycle.cs` |
| `s3.object-annotation-invalid-utf8-payload-rejected` | `5861b92` | ported | `S3/ObjectAnnotationInvalidUtf8PayloadRejected.cs` |
| `s3.object-annotation-name-too-long-rejected` | `4df2823` | ported | `S3/ObjectAnnotationNameTooLongRejected.cs` |
| `s3.object-annotation-nonexistent-version-rejected` | `abd0811` | ported | `S3/ObjectAnnotationNonexistentVersionRejected.cs` |
| `s3.object-annotation-not-found-errors` | `4df2823` | ported | `S3/ObjectAnnotationNotFoundErrors.cs` |
| `s3.object-annotation-payload-over-one-mib-rejected` | `5861b92` | ported | `S3/ObjectAnnotationPayloadOverOneMibRejected.cs` |
| `s3.object-annotation-reserved-prefix-rejected` | `4df2823` | ported | `S3/ObjectAnnotationReservedPrefixRejected.cs` |
| `s3.object-annotation-roundtrip` | `4df2823` | ported | `S3/ObjectAnnotationRoundtrip.cs` |
| `s3.object-annotation-validation-errors-rejected` | `4df2823` | ported | `S3/ObjectAnnotationValidationErrorsRejected.cs` |
| `s3.object-attributes-reflects-state` | `4df2823` | ported | `S3/ObjectAttributesReflectsState.cs` |
| `s3.object-attributes-returns-metadata` | `4df2823` | ported | `S3/ObjectAttributesReturnsMetadata.cs` |
| `s3.object-inline-tagging-count-limit-boundary` | `abd0811` | ported | `S3/ObjectInlineTaggingCountLimitBoundary.cs` |
| `s3.object-inline-tagging-value-length-limit-boundary` | `abd0811` | ported | `S3/ObjectInlineTaggingValueLengthLimitBoundary.cs` |
| `s3.object-key-1024-bytes-boundary-rejected` | `4df2823` | ported | `S3/ObjectKey1024BytesBoundaryRejected.cs` |
| `s3.object-legal-hold-blocks-delete` | `4df2823` | ported | `S3/ObjectLegalHoldBlocksDelete.cs` |
| `s3.object-legal-hold-lifecycle` | `4df2823` | ported | `S3/ObjectLegalHoldLifecycle.cs` |
| `s3.object-legal-hold-read-in-a-missing-bucket-rejected` | `f50b34c` | ported | `S3/ObjectLegalHoldReadInAMissingBucketRejected.cs` |
| `s3.object-legal-hold-requires-object-lock-rejected` | `4df2823` | ported | `S3/ObjectLegalHoldRequiresObjectLockRejected.cs` |
| `s3.object-legal-hold-roundtrip` | `4df2823` | ported | `S3/ObjectLegalHoldRoundtrip.cs` |
| `s3.object-lock-configuration-put-with-a-wrong-sha1-rejected-and-no-default-applies` | `8105249` | ported | `S3/ObjectLockConfigurationPutWithAWrongSha1RejectedAndNoDefaultApplies.cs` |
| `s3.object-lock-configuration-read-of-an-absent-bucket-rejected` | `f50b34c` | ported | `S3/ObjectLockConfigurationReadOfAnAbsentBucketRejected.cs` |
| `s3.object-lock-configuration-roundtrip` | `4df2823` | ported | `S3/ObjectLockConfigurationRoundtrip.cs` |
| `s3.object-lock-configuration-without-rule-clears-default-retention` | `5861b92` | ported | `S3/ObjectLockConfigurationWithoutRuleClearsDefaultRetention.cs` |
| `s3.object-lock-default-retention-of-zero-days-rejected` | `5861b92` | ported | `S3/ObjectLockDefaultRetentionOfZeroDaysRejected.cs` |
| `s3.object-lock-default-retention-with-days-and-years-rejected` | `5861b92` | ported | `S3/ObjectLockDefaultRetentionWithDaysAndYearsRejected.cs` |
| `s3.object-lock-enable-on-versioned-bucket` | `4df2823` | ported | `S3/ObjectLockEnableOnVersionedBucket.cs` |
| `s3.object-lock-event-hold-requires-mode-duration-and-floor-date-rejected` | `4df2823` | ported | `S3/ObjectLockEventHoldRequiresModeDurationAndFloorDateRejected.cs` |
| `s3.object-lock-on-suspended-versioning-bucket-rejected` | `5861b92` | ported | `S3/ObjectLockOnSuspendedVersioningBucketRejected.cs` |
| `s3.object-lock-ops-require-lock-enabled-bucket` | `4df2823` | ported | `S3/ObjectLockOpsRequireLockEnabledBucket.cs` |
| `s3.object-lock-reads-on-a-deleted-lock-bucket-return-no-such-bucket` | `f50b34c` | ported | `S3/ObjectLockReadsOnADeletedLockBucketReturnNoSuchBucket.cs` |
| `s3.object-lock-replication-with-get-wildcard-role-carries-legal-hold-to-replica` | `5861b92` | ported | `S3/ObjectLockReplicationWithGetWildcardRoleCarriesLegalHoldToReplica.cs` |
| `s3.object-lock-requires-versioning-rejected` | `4df2823` | ported | `S3/ObjectLockRequiresVersioningRejected.cs` |
| `s3.object-lock-subresource-puts-leave-the-object-body-and-versions-intact` | `4df2823` | ported | `S3/ObjectLockSubresourcePutsLeaveTheObjectBodyAndVersionsIntact.cs` |
| `s3.object-metadata-unicode-value-round-trip` | `4df2823` | ported | `S3/ObjectMetadataUnicodeValueRoundTrip.cs` |
| `s3.object-overwrite-and-delete-discard-annotations` | `5861b92` | ported | `S3/ObjectOverwriteAndDeleteDiscardAnnotations.cs` |
| `s3.object-overwrite-discards-annotations-of-the-replaced-object` | `5861b92` | ported | `S3/ObjectOverwriteDiscardsAnnotationsOfTheReplacedObject.cs` |
| `s3.object-ownership-enforced-blocks-object-acl` | `4df2823` | ported | `S3/ObjectOwnershipEnforcedBlocksObjectAcl.cs` |
| `s3.object-put-get-delete` | `4df2823` | ported | `S3/ObjectPutGetDelete.cs` |
| `s3.object-retention-compliance-cannot-shorten` | `4df2823` | ported | `S3/ObjectRetentionComplianceCannotShorten.cs` |
| `s3.object-retention-governance-blocks-delete` | `4df2823` | ported | `S3/ObjectRetentionGovernanceBlocksDelete.cs` |
| `s3.object-retention-governance-bypass-delete` | `4df2823` | ported | `S3/ObjectRetentionGovernanceBypassDelete.cs` |
| `s3.object-retention-is-scoped-to-the-version-it-was-put-on` | `5861b92` | ported | `S3/ObjectRetentionIsScopedToTheVersionItWasPutOn.cs` |
| `s3.object-retention-lifecycle` | `4df2823` | ported | `S3/ObjectRetentionLifecycle.cs` |
| `s3.object-retention-mode-outside-enum-rejected` | `5861b92` | ported | `S3/ObjectRetentionModeOutsideEnumRejected.cs` |
| `s3.object-retention-put-with-a-crc32-of-other-bytes-rejected` | `8105249` | ported | `S3/ObjectRetentionPutWithACrc32OfOtherBytesRejected.cs` |
| `s3.object-retention-roundtrip` | `4df2823` | ported | `S3/ObjectRetentionRoundtrip.cs` |
| `s3.object-retention-shorten-governance-without-bypass-rejected` | `4df2823` | ported | `S3/ObjectRetentionShortenGovernanceWithoutBypassRejected.cs` |
| `s3.object-retention-until-date-enforces-window` | `4df2823` | ported | `S3/ObjectRetentionUntilDateEnforcesWindow.cs` |
| `s3.object-storage-class-reflected` | `4df2823` | ported | `S3/ObjectStorageClassReflected.cs` |
| `s3.object-system-metadata-roundtrip` | `4df2823` | ported | `S3/ObjectSystemMetadataRoundtrip.cs` |
| `s3.object-tag-key-past-128-or-value-past-256-characters-rejected` | `5861b92` | ported | `S3/ObjectTagKeyPast128OrValuePast256CharactersRejected.cs` |
| `s3.object-tag-keys-differing-only-in-case-are-distinct-tags` | `5861b92` | ported | `S3/ObjectTagKeysDifferingOnlyInCaseAreDistinctTags.cs` |
| `s3.object-tag-limits-count-utf16-units-of-supplementary-letters-rejected` | `5861b92` | ported | `S3/ObjectTagLimitsCountUtf16UnitsOfSupplementaryLettersRejected.cs` |
| `s3.object-tag-set-changes-keep-annotations-on-the-same-version` | `5861b92` | ported | `S3/ObjectTagSetChangesKeepAnnotationsOnTheSameVersion.cs` |
| `s3.object-tagging-delete` | `4df2823` | ported | `S3/ObjectTaggingDelete.cs` |
| `s3.object-tagging-exceeds-limit-rejected` | `4df2823` | ported | `S3/ObjectTaggingExceedsLimitRejected.cs` |
| `s3.object-tagging-roundtrip` | `4df2823` | ported | `S3/ObjectTaggingRoundtrip.cs` |
| `s3.object-tags-do-not-satisfy-a-bucket-resource-tag-condition-get-denied` | `8105249` | ported | `S3/ObjectTagsDoNotSatisfyABucketResourceTagConditionGetDenied.cs` |
| `s3.object-torrent-retrieval` | `4df2823` | ported | `S3/ObjectTorrentRetrieval.cs` |
| `s3.object-user-metadata-keys-lowercased` | `4df2823` | ported | `S3/ObjectUserMetadataKeysLowercased.cs` |
| `s3.object-writer-copy-with-exec-read-canned-acl-adds-one-read-grant` | `f50b34c` | ported | `S3/ObjectWriterCopyWithExecReadCannedAclAddsOneReadGrant.cs` |
| `s3.objects-totalling-over-128-mib-across-three-buckets-all-read-back` | `4df2823` | ported | `S3/ObjectsTotallingOver128MibAcrossThreeBucketsAllReadBack.cs` |
| `s3.op-contract-delete-bucket` | `4df2823` | ported | `S3/OpContractDeleteBucket.cs` |
| `s3.op-contract-delete-bucket-cors` | `4df2823` | ported | `S3/OpContractDeleteBucketCors.cs` |
| `s3.op-contract-delete-bucket-lifecycle` | `4df2823` | ported | `S3/OpContractDeleteBucketLifecycle.cs` |
| `s3.op-contract-delete-bucket-metrics-configuration` | `4df2823` | ported | `S3/OpContractDeleteBucketMetricsConfiguration.cs` |
| `s3.op-contract-delete-bucket-policy` | `4df2823` | ported | `S3/OpContractDeleteBucketPolicy.cs` |
| `s3.op-contract-delete-bucket-tagging` | `4df2823` | ported | `S3/OpContractDeleteBucketTagging.cs` |
| `s3.op-contract-delete-object-tagging` | `4df2823` | ported | `S3/OpContractDeleteObjectTagging.cs` |
| `s3.op-contract-delete-objects` | `4df2823` | ported | `S3/OpContractDeleteObjects.cs` |
| `s3.op-contract-delete-public-access-block` | `4df2823` | ported | `S3/OpContractDeletePublicAccessBlock.cs` |
| `s3.op-contract-get-bucket-cors` | `4df2823` | ported | `S3/OpContractGetBucketCors.cs` |
| `s3.op-contract-get-bucket-lifecycle-configuration` | `4df2823` | ported | `S3/OpContractGetBucketLifecycleConfiguration.cs` |
| `s3.op-contract-get-bucket-location` | `4df2823` | ported | `S3/OpContractGetBucketLocation.cs` |
| `s3.op-contract-get-bucket-metrics-configuration` | `4df2823` | ported | `S3/OpContractGetBucketMetricsConfiguration.cs` |
| `s3.op-contract-get-bucket-notification-configuration` | `4df2823` | ported | `S3/OpContractGetBucketNotificationConfiguration.cs` |
| `s3.op-contract-get-bucket-policy` | `4df2823` | ported | `S3/OpContractGetBucketPolicy.cs` |
| `s3.op-contract-getBucketTagging` | `4df2823` | ported | `S3/OpContractGetBucketTagging.cs` |
| `s3.op-contract-getBucketVersioning` | `4df2823` | ported | `S3/OpContractGetBucketVersioning.cs` |
| `s3.op-contract-getObjectTagging` | `4df2823` | ported | `S3/OpContractGetObjectTagging.cs` |
| `s3.op-contract-getPublicAccessBlock` | `4df2823` | ported | `S3/OpContractGetPublicAccessBlock.cs` |
| `s3.op-contract-headBucket` | `4df2823` | ported | `S3/OpContractHeadBucket.cs` |
| `s3.op-contract-listBucketMetricsConfigurations` | `4df2823` | ported | `S3/OpContractListBucketMetricsConfigurations.cs` |
| `s3.op-contract-listObjectVersions` | `4df2823` | ported | `S3/OpContractListObjectVersions.cs` |
| `s3.op-contract-listObjectsV2` | `4df2823` | ported | `S3/OpContractListObjectsV2.cs` |
| `s3.op-contract-put-bucket-tagging-invalid-tag-rejected` | `4df2823` | ported | `S3/OpContractPutBucketTaggingInvalidTagRejected.cs` |
| `s3.op-contract-put-object-tagging-invalid-tag-rejected` | `4df2823` | ported | `S3/OpContractPutObjectTaggingInvalidTagRejected.cs` |
| `s3.op-contract-putBucketCors` | `4df2823` | ported | `S3/OpContractPutBucketCors.cs` |
| `s3.op-contract-putBucketLifecycleConfiguration` | `4df2823` | ported | `S3/OpContractPutBucketLifecycleConfiguration.cs` |
| `s3.op-contract-putBucketMetricsConfiguration` | `4df2823` | ported | `S3/OpContractPutBucketMetricsConfiguration.cs` |
| `s3.op-contract-putBucketNotificationConfiguration` | `4df2823` | not ported | Lambda functions, with IAM roles |
| `s3.op-contract-putBucketVersioning` | `4df2823` | ported | `S3/OpContractPutBucketVersioning.cs` |
| `s3.op-contract-uploadPartCopy` | `4df2823` | ported | `S3/OpContractUploadPartCopy.cs` |
| `s3.owner-enforced-put-object-acl-rejected-even-for-an-owner-only-body` | `f50b34c` | ported | `S3/OwnerEnforcedPutObjectAclRejectedEvenForAnOwnerOnlyBody.cs` |
| `s3.ownership-controls-lowercase-value-rejected-and-object-writer-acls-still-accepted` | `5861b92` | ported | `S3/OwnershipControlsLowercaseValueRejectedAndObjectWriterAclsStillAccepted.cs` |
| `s3.part-number-get-of-a-composite-sha256-upload-returns-that-parts-checksum` | `5861b92` | ported | `S3/PartNumberGetOfACompositeSha256UploadReturnsThatPartsChecksum.cs` |
| `s3.part-number-get-of-a-full-object-crc32-upload-returns-no-checksum` | `5861b92` | ported | `S3/PartNumberGetOfAFullObjectCrc32UploadReturnsNoChecksum.cs` |
| `s3.part-number-on-a-noncurrent-single-part-version-rejected` | `5861b92` | ported | `S3/PartNumberOnANoncurrentSinglePartVersionRejected.cs` |
| `s3.part-number-read-follows-the-addressed-object-version` | `5861b92` | ported | `S3/PartNumberReadFollowsTheAddressedObjectVersion.cs` |
| `s3.part-number-reads-of-a-sparsely-numbered-multipart-object` | `5861b92` | ported | `S3/PartNumberReadsOfASparselyNumberedMultipartObject.cs` |
| `s3.post-form-fields-before-the-file-over-20-kb-rejected` | `5861b92` | ported | `S3/PostFormFieldsBeforeTheFileOver20KbRejected.cs` |
| `s3.post-form-with-two-file-parts-rejected` | `5861b92` | ported | `S3/PostFormWithTwoFilePartsRejected.cs` |
| `s3.post-object-cache-control-and-disposition-fields-are-served-on-get` | `8105249` | ported | `S3/PostObjectCacheControlAndDispositionFieldsAreServedOnGet.cs` |
| `s3.post-object-content-length-range-maximum-stored-one-byte-over-rejected` | `f50b34c` | ported | `S3/PostObjectContentLengthRangeMaximumStoredOneByteOverRejected.cs` |
| `s3.post-object-eq-metadata-condition-mismatch-rejected` | `f50b34c` | ported | `S3/PostObjectEqMetadataConditionMismatchRejected.cs` |
| `s3.post-object-file-one-byte-under-the-policy-minimum-rejected` | `5861b92` | ported | `S3/PostObjectFileOneByteUnderThePolicyMinimumRejected.cs` |
| `s3.post-object-form-field-missing-from-the-policy-rejected` | `f50b34c` | ported | `S3/PostObjectFormFieldMissingFromThePolicyRejected.cs` |
| `s3.post-object-form-upload-enforces-its-policy-conditions` | `4df2823` | ported | `S3/PostObjectFormUploadEnforcesItsPolicyConditions.cs` |
| `s3.post-object-form-without-a-storage-class-lands-in-the-bucket-default` | `f50b34c` | ported | `S3/PostObjectFormWithoutAStorageClassLandsInTheBucketDefault.cs` |
| `s3.post-object-form-without-or-with-two-files-rejected` | `5861b92` | ported | `S3/PostObjectFormWithoutOrWithTwoFilesRejected.cs` |
| `s3.post-object-rejects-wrong-key-and-stripped-algorithm` | `5861b92` | known gap: Other | `S3/PostObjectRejectsWrongKeyAndStrippedAlgorithm.cs` |
| `s3.post-object-requires-valid-policy-signature` | `5861b92` | ported | `S3/PostObjectRequiresValidPolicySignature.cs` |
| `s3.post-object-server-side-encryption-field-outside-enum-rejected` | `8105249` | ported | `S3/PostObjectServerSideEncryptionFieldOutsideEnumRejected.cs` |
| `s3.post-object-sha256-checksum-field-mismatch-rejected` | `8105249` | ported | `S3/PostObjectSha256ChecksumFieldMismatchRejected.cs` |
| `s3.post-object-storage-class-field-outside-enum-rejected` | `8105249` | ported | `S3/PostObjectStorageClassFieldOutsideEnumRejected.cs` |
| `s3.post-object-success-action-redirect-appends-bucket-key-and-etag` | `f50b34c` | ported | `S3/PostObjectSuccessActionRedirectAppendsBucketKeyAndEtag.cs` |
| `s3.post-object-success-action-status-200-or-unlisted-value-selects-the-empty-reply` | `f50b34c` | ported | `S3/PostObjectSuccessActionStatus200OrUnlistedValueSelectsTheEmptyReply.cs` |
| `s3.post-object-url-encoded-form-rejected-and-stores-nothing` | `5861b92` | ported | `S3/PostObjectUrlEncodedFormRejectedAndStoresNothing.cs` |
| `s3.post-object-website-redirect-location-field-without-prefix-rejected` | `8105249` | ported | `S3/PostObjectWebsiteRedirectLocationFieldWithoutPrefixRejected.cs` |
| `s3.post-object-with-valid-policy-stores-the-object` | `5861b92` | ported | `S3/PostObjectWithValidPolicyStoresTheObject.cs` |
| `s3.post-object-without-x-amz-date-rejected` | `5861b92` | ported | `S3/PostObjectWithoutXAmzDateRejected.cs` |
| `s3.post-object-x-ignore-field-is-not-stored` | `5861b92` | ported | `S3/PostObjectXIgnoreFieldIsNotStored.cs` |
| `s3.post-upload-tagging-field-that-is-not-tagging-xml-rejected-and-stores-nothing` | `8105249` | ported | `S3/PostUploadTaggingFieldThatIsNotTaggingXmlRejectedAndStoresNothing.cs` |
| `s3.prefix-and-delimiter-list-second-level-subdirectories` | `5861b92` | ported | `S3/PrefixAndDelimiterListSecondLevelSubdirectories.cs` |
| `s3.presigned-get` | `4df2823` | ported | `S3/PresignedGet.cs` |
| `s3.presigned-get-of-a-delete-marker-version-rejected-while-the-data-version-url-serves` | `5861b92` | ported | `S3/PresignedGetOfADeleteMarkerVersionRejectedWhileTheDataVersionUrlServes.cs` |
| `s3.presigned-key-climbing-above-url-root-rejected` | `5861b92` | ported | `S3/PresignedKeyClimbingAboveUrlRootRejected.cs` |
| `s3.presigned-post-below-content-length-range-minimum-rejected` | `5861b92` | ported | `S3/PresignedPostBelowContentLengthRangeMinimumRejected.cs` |
| `s3.presigned-post-expired-policy-rejected-and-writes-nothing` | `4df2823` | ported | `S3/PresignedPostExpiredPolicyRejectedAndWritesNothing.cs` |
| `s3.presigned-post-form-upload-substitutes-filename-and-matches-content-type` | `4df2823` | ported | `S3/PresignedPostFormUploadSubstitutesFilenameAndMatchesContentType.cs` |
| `s3.presigned-put` | `4df2823` | ported | `S3/PresignedPut.cs` |
| `s3.presigned-put-content-md5-mismatch-rejected-keeps-the-stored-object` | `5861b92` | ported | `S3/PresignedPutContentMd5MismatchRejectedKeepsTheStoredObject.cs` |
| `s3.presigned-put-requires-every-signed-header-and-refuses-an-over-week-expiry` | `4df2823` | ported | `S3/PresignedPutRequiresEverySignedHeaderAndRefusesAnOverWeekExpiry.cs` |
| `s3.presigned-put-signed-if-none-match-over-a-live-key-rejected-then-plain-url-replaces-it` | `8105249` | ported | `S3/PresignedPutSignedIfNoneMatchOverALiveKeyRejectedThenPlainUrlReplacesIt.cs` |
| `s3.presigned-put-with-a-content-type-other-than-the-signed-one-rejected-and-keeps-the-version` | `f50b34c` | ported | `S3/PresignedPutWithAContentTypeOtherThanTheSignedOneRejectedAndKeepsTheVersion.cs` |
| `s3.presigned-upload-part-urls-assemble-a-multipart-object-read-by-presigned-ranged-get` | `4df2823` | ported | `S3/PresignedUploadPartUrlsAssembleAMultipartObjectReadByPresignedRangedGet.cs` |
| `s3.presigned-url-signed-for-host-only-refuses-unsigned-x-amz-headers` | `f50b34c` | ported | `S3/PresignedUrlSignedForHostOnlyRefusesUnsignedXAmzHeaders.cs` |
| `s3.presigned-urls-ignore-unsigned-browser-headers-tampered-signature-rejected` | `f50b34c` | ported | `S3/PresignedUrlsIgnoreUnsignedBrowserHeadersTamperedSignatureRejected.cs` |
| `s3.private-bucket-website-404-routing-rule-never-fires-as-missing-keys-are-denied` | `8105249` | ported | `S3/PrivateBucketWebsite404RoutingRuleNeverFiresAsMissingKeysAreDenied.cs` |
| `s3.private-bucket-website-endpoint-denies-then-reports-no-configuration-after-delete` | `8105249` | ported | `S3/PrivateBucketWebsiteEndpointDeniesThenReportsNoConfigurationAfterDelete.cs` |
| `s3.private-bucket-website-prefix-routing-rule-redirects-without-granting-read` | `8105249` | ported | `S3/PrivateBucketWebsitePrefixRoutingRuleRedirectsWithoutGrantingRead.cs` |
| `s3.public-access-block` | `4df2823` | ported | `S3/PublicAccessBlock.cs` |
| `s3.public-access-block-blocks-public-acl` | `4df2823` | ported | `S3/PublicAccessBlockBlocksPublicAcl.cs` |
| `s3.public-access-block-rejects-public-policy` | `4df2823` | ported | `S3/PublicAccessBlockRejectsPublicPolicy.cs` |
| `s3.public-access-block-state-machine` | `4df2823` | ported | `S3/PublicAccessBlockStateMachine.cs` |
| `s3.public-acl-on-an-owner-enforced-bucket-rejected` | `5861b92` | ported | `S3/PublicAclOnAnOwnerEnforcedBucketRejected.cs` |
| `s3.put-bucket-accelerate-configuration-directory-bucket-rejected` | `abd0811` | ported | `S3/PutBucketAccelerateConfigurationDirectoryBucketRejected.cs` |
| `s3.put-bucket-accelerate-configuration-dotted-bucket-name-rejected` | `abd0811` | ported | `S3/PutBucketAccelerateConfigurationDottedBucketNameRejected.cs` |
| `s3.put-bucket-acl-with-101-grants-rejected` | `5861b92` | ported | `S3/PutBucketAclWith101GrantsRejected.cs` |
| `s3.put-bucket-cors-over-100-rules-rejected` | `abd0811` | ported | `S3/PutBucketCorsOver100RulesRejected.cs` |
| `s3.put-bucket-cors-unlisted-checksum-algorithm-hint-rejected` | `763441b` | ported | `S3/PutBucketCorsUnlistedChecksumAlgorithmHintRejected.cs` |
| `s3.put-bucket-encryption-denied-default-unchanged-twin-role-applies-kms` | `abd0811` | ported | `S3/PutBucketEncryptionDeniedDefaultUnchangedTwinRoleAppliesKms.cs` |
| `s3.put-bucket-encryption-lowercase-sse-algorithm-rejected` | `5861b92` | ported | `S3/PutBucketEncryptionLowercaseSseAlgorithmRejected.cs` |
| `s3.put-bucket-encryption-unknown-blocked-encryption-type-rejected` | `5861b92` | ported | `S3/PutBucketEncryptionUnknownBlockedEncryptionTypeRejected.cs` |
| `s3.put-bucket-logging-accepts-requester-pays-destination` | `5861b92` | ported | `S3/PutBucketLoggingAcceptsRequesterPaysDestination.cs` |
| `s3.put-bucket-logging-access-point-alias-target-rejected` | `5861b92` | not ported | S3 Control access points |
| `s3.put-bucket-logging-nonexistent-target-bucket-rejected` | `abd0811` | ported | `S3/PutBucketLoggingNonexistentTargetBucketRejected.cs` |
| `s3.put-bucket-metrics-configuration-invalid-id-rejected` | `4df2823` | ported | `S3/PutBucketMetricsConfigurationInvalidIdRejected.cs` |
| `s3.put-bucket-policy-unlisted-checksum-algorithm-hint-rejected` | `763441b` | ported | `S3/PutBucketPolicyUnlistedChecksumAlgorithmHintRejected.cs` |
| `s3.put-bucket-replication-empty-destination-account-rejected` | `5861b92` | ported | `S3/PutBucketReplicationEmptyDestinationAccountRejected.cs` |
| `s3.put-bucket-replication-metrics-without-status-rejected` | `5861b92` | ported | `S3/PutBucketReplicationMetricsWithoutStatusRejected.cs` |
| `s3.put-bucket-replication-with-a-role-name-instead-of-an-arn-rejected` | `5861b92` | ported | `S3/PutBucketReplicationWithARoleNameInsteadOfAnArnRejected.cs` |
| `s3.put-bucket-tagging-existing-key-takes-the-new-value` | `5861b92` | ported | `S3/PutBucketTaggingExistingKeyTakesTheNewValue.cs` |
| `s3.put-bucket-tagging-rejected-under-abac-while-get-bucket-tagging-still-lists-tags` | `5861b92` | ported | `S3/PutBucketTaggingRejectedUnderAbacWhileGetBucketTaggingStillListsTags.cs` |
| `s3.put-bucket-tagging-rejected-while-bucket-abac-is-enabled` | `5861b92` | ported | `S3/PutBucketTaggingRejectedWhileBucketAbacIsEnabled.cs` |
| `s3.put-bucket-tagging-unlisted-checksum-algorithm-hint-rejected` | `763441b` | ported | `S3/PutBucketTaggingUnlistedChecksumAlgorithmHintRejected.cs` |
| `s3.put-bucket-tagging-with-an-empty-tag-set-clears-the-bucket-tags` | `5861b92` | ported | `S3/PutBucketTaggingWithAnEmptyTagSetClearsTheBucketTags.cs` |
| `s3.put-bucket-versioning-lowercase-status-rejected` | `5861b92` | ported | `S3/PutBucketVersioningLowercaseStatusRejected.cs` |
| `s3.put-get-roundtrip-binary` | `4df2823` | ported | `S3/PutGetRoundtripBinary.cs` |
| `s3.put-object-acl-canned-and-policy-together-rejected` | `abd0811` | ported | `S3/PutObjectAclCannedAndPolicyTogetherRejected.cs` |
| `s3.put-object-acl-grant-set-replaces-the-previous-acl-whole` | `5861b92` | ported | `S3/PutObjectAclGrantSetReplacesThePreviousAclWhole.cs` |
| `s3.put-object-acl-no-such-key` | `4df2823` | ported | `S3/PutObjectAclNoSuchKey.cs` |
| `s3.put-object-acl-on-a-permanently-deleted-version-rejected` | `5861b92` | ported | `S3/PutObjectAclOnAPermanentlyDeletedVersionRejected.cs` |
| `s3.put-object-acl-over-100-grants-rejected` | `5861b92` | ported | `S3/PutObjectAclOver100GrantsRejected.cs` |
| `s3.put-object-acl-policy-without-owner-rejected` | `5861b92` | ported | `S3/PutObjectAclPolicyWithoutOwnerRejected.cs` |
| `s3.put-object-acl-unknown-permission-value-rejected` | `5861b92` | ported | `S3/PutObjectAclUnknownPermissionValueRejected.cs` |
| `s3.put-object-acl-with-version-id-changes-only-that-version` | `5861b92` | ported | `S3/PutObjectAclWithVersionIdChangesOnlyThatVersion.cs` |
| `s3.put-object-annotation-empty-name-rejected` | `5861b92` | ported | `S3/PutObjectAnnotationEmptyNameRejected.cs` |
| `s3.put-object-annotation-invalid-utf8-payload-rejected` | `5861b92` | ported | `S3/PutObjectAnnotationInvalidUtf8PayloadRejected.cs` |
| `s3.put-object-annotation-limits` | `4df2823` | ported | `S3/PutObjectAnnotationLimits.cs` |
| `s3.put-object-annotation-on-delete-marker-version-rejected` | `5861b92` | ported | `S3/PutObjectAnnotationOnDeleteMarkerVersionRejected.cs` |
| `s3.put-object-annotation-on-sse-c-object-rejected` | `5861b92` | ported | `S3/PutObjectAnnotationOnSseCObjectRejected.cs` |
| `s3.put-object-append-across-bucket-encryption-change-rejected` | `5861b92` | ported | `S3/PutObjectAppendAcrossBucketEncryptionChangeRejected.cs` |
| `s3.put-object-append-conditional-offset-contention` | `abd0811` | ported | `S3/PutObjectAppendConditionalOffsetContention.cs` |
| `s3.put-object-append-with-an-empty-body-rejected` | `8105249` | ported | `S3/PutObjectAppendWithAnEmptyBodyRejected.cs` |
| `s3.put-object-append-with-user-metadata-to-an-existing-object-rejected` | `8105249` | ported | `S3/PutObjectAppendWithUserMetadataToAnExistingObjectRejected.cs` |
| `s3.put-object-append-write-offset-rejected` | `abd0811` | ported | `S3/PutObjectAppendWriteOffsetRejected.cs` |
| `s3.put-object-bad-content-md5-rejected` | `4df2823` | ported | `S3/PutObjectBadContentMd5Rejected.cs` |
| `s3.put-object-body-altered-after-signing-rejected-and-nothing-stored` | `5861b92` | ported | `S3/PutObjectBodyAlteredAfterSigningRejectedAndNothingStored.cs` |
| `s3.put-object-bucket-key-header-off-leaves-the-bucket-default-on` | `8105249` | ported | `S3/PutObjectBucketKeyHeaderOffLeavesTheBucketDefaultOn.cs` |
| `s3.put-object-bucket-key-header-on-leaves-the-bucket-default-off` | `8105249` | ported | `S3/PutObjectBucketKeyHeaderOnLeavesTheBucketDefaultOff.cs` |
| `s3.put-object-conditional-write-optimistic-lock` | `4df2823` | ported | `S3/PutObjectConditionalWriteOptimisticLock.cs` |
| `s3.put-object-crc32c-algorithm-stores-the-castagnoli-digest-of-the-body` | `f50b34c` | ported | `S3/PutObjectCrc32cAlgorithmStoresTheCastagnoliDigestOfTheBody.cs` |
| `s3.put-object-customer-key-with-server-side-encryption-header-rejected` | `5861b92` | ported | `S3/PutObjectCustomerKeyWithServerSideEncryptionHeaderRejected.cs` |
| `s3.put-object-directory-bucket-extra-encryption-context-pair-rejected` | `f50b34c` | ported | `S3/PutObjectDirectoryBucketExtraEncryptionContextPairRejected.cs` |
| `s3.put-object-encoded-word-metadata-spellings-read-back-as-one-value` | `5861b92` | ported | `S3/PutObjectEncodedWordMetadataSpellingsReadBackAsOneValue.cs` |
| `s3.put-object-encryption-type-mismatch` | `4df2823` | ported | `S3/PutObjectEncryptionTypeMismatch.cs` |
| `s3.put-object-encryption-type-mismatch-rejected` | `abd0811` | ported | `S3/PutObjectEncryptionTypeMismatchRejected.cs` |
| `s3.put-object-etag-follows-content-not-metadata` | `8105249` | ported | `S3/PutObjectEtagFollowsContentNotMetadata.cs` |
| `s3.put-object-event-hold-with-days-and-years-rejected` | `8105249` | ported | `S3/PutObjectEventHoldWithDaysAndYearsRejected.cs` |
| `s3.put-object-if-match-conditional` | `4df2823` | ported | `S3/PutObjectIfMatchConditional.cs` |
| `s3.put-object-if-match-matches-an-etag-restored-by-rewriting-identical-bytes` | `4df2823` | ported | `S3/PutObjectIfMatchMatchesAnEtagRestoredByRewritingIdenticalBytes.cs` |
| `s3.put-object-if-match-on-an-etag-replaced-by-new-content-rejected` | `8105249` | ported | `S3/PutObjectIfMatchOnAnEtagReplacedByNewContentRejected.cs` |
| `s3.put-object-if-match-refuses-a-composite-etag-replaced-by-another-multipart-upload` | `4df2823` | ported | `S3/PutObjectIfMatchRefusesACompositeEtagReplacedByAnotherMultipartUpload.cs` |
| `s3.put-object-if-match-takes-a-multipart-etag-and-refuses-it-once-stale` | `4df2823` | ported | `S3/PutObjectIfMatchTakesAMultipartEtagAndRefusesItOnceStale.cs` |
| `s3.put-object-if-none-match-precondition` | `4df2823` | ported | `S3/PutObjectIfNoneMatchPrecondition.cs` |
| `s3.put-object-if-none-match-with-an-etag-value-rejected` | `5861b92` | ported | `S3/PutObjectIfNoneMatchWithAnEtagValueRejected.cs` |
| `s3.put-object-inline-tag-key-past-128-characters-rejected` | `5861b92` | ported | `S3/PutObjectInlineTagKeyPast128CharactersRejected.cs` |
| `s3.put-object-inline-tag-set-holds-ten-and-eleven-rejected` | `5861b92` | ported | `S3/PutObjectInlineTagSetHoldsTenAndElevenRejected.cs` |
| `s3.put-object-invalid-request-rejected` | `4df2823` | ported | `S3/PutObjectInvalidRequestRejected.cs` |
| `s3.put-object-invalid-write-offset` | `abd0811` | ported | `S3/PutObjectInvalidWriteOffset.cs` |
| `s3.put-object-invalid-write-offset-rejected` | `abd0811` | ported | `S3/PutObjectInvalidWriteOffsetRejected.cs` |
| `s3.put-object-legal-hold-header-without-object-lock-rejected` | `5861b92` | ported | `S3/PutObjectLegalHoldHeaderWithoutObjectLockRejected.cs` |
| `s3.put-object-lock-mode-without-retain-until-date-rejected` | `5861b92` | ported | `S3/PutObjectLockModeWithoutRetainUntilDateRejected.cs` |
| `s3.put-object-lock-retention-without-an-integrity-checksum-rejected` | `5861b92` | ported | `S3/PutObjectLockRetentionWithoutAnIntegrityChecksumRejected.cs` |
| `s3.put-object-md5-checksum-is-served-back-and-equals-the-etag-digest` | `5861b92` | ported | `S3/PutObjectMd5ChecksumIsServedBackAndEqualsTheEtagDigest.cs` |
| `s3.put-object-metadata-exceeding-two-kib-rejected` | `abd0811` | ported | `S3/PutObjectMetadataExceedingTwoKibRejected.cs` |
| `s3.put-object-overwrite-replaces-the-object-acl` | `8105249` | ported | `S3/PutObjectOverwriteReplacesTheObjectAcl.cs` |
| `s3.put-object-policy-requires-if-none-match-header` | `4df2823` | ported | `S3/PutObjectPolicyRequiresIfNoneMatchHeader.cs` |
| `s3.put-object-precomputed-crc64nvme-is-stored-and-served-back` | `5861b92` | ported | `S3/PutObjectPrecomputedCrc64nvmeIsStoredAndServedBack.cs` |
| `s3.put-object-retain-until-date-in-the-past-rejected` | `5861b92` | ported | `S3/PutObjectRetainUntilDateInThePastRejected.cs` |
| `s3.put-object-retain-until-date-without-lock-mode-rejected` | `5861b92` | ported | `S3/PutObjectRetainUntilDateWithoutLockModeRejected.cs` |
| `s3.put-object-retention-event-hold-duration-past-its-maximum-rejected` | `f50b34c` | ported | `S3/PutObjectRetentionEventHoldDurationPastItsMaximumRejected.cs` |
| `s3.put-object-retention-event-hold-reads-back-and-release-fixes-the-retain-until-date` | `f50b34c` | ported | `S3/PutObjectRetentionEventHoldReadsBackAndReleaseFixesTheRetainUntilDate.cs` |
| `s3.put-object-sha1-checksum-round-trip-and-bad-digest-rejected` | `4df2823` | ported | `S3/PutObjectSha1ChecksumRoundTripAndBadDigestRejected.cs` |
| `s3.put-object-sha256-checksum-is-listed-and-replaced-by-an-overwrite` | `5861b92` | ported | `S3/PutObjectSha256ChecksumIsListedAndReplacedByAnOverwrite.cs` |
| `s3.put-object-sha512-algorithm-header-without-a-checksum-rejected` | `5861b92` | ported | `S3/PutObjectSha512AlgorithmHeaderWithoutAChecksumRejected.cs` |
| `s3.put-object-sha512-checksum-algorithm-round-trips` | `5861b92` | ported | `S3/PutObjectSha512ChecksumAlgorithmRoundTrips.cs` |
| `s3.put-object-sha512-mismatch-rejected-and-no-object-lands` | `5861b92` | ported | `S3/PutObjectSha512MismatchRejectedAndNoObjectLands.cs` |
| `s3.put-object-sse-kms-encryption-context-round-trips-then-malformed-rejected` | `4df2823` | not ported | KMS keys |
| `s3.put-object-sse-kms-under-rsa-key-rejected-symmetric-key-accepted` | `f50b34c` | not ported | KMS keys |
| `s3.put-object-sse-s3-header-in-kms-session-rejected` | `5861b92` | ported | `S3/PutObjectSseS3HeaderInKmsSessionRejected.cs` |
| `s3.put-object-tag-value-of-257-two-byte-letters-rejected` | `5861b92` | ported | `S3/PutObjectTagValueOf257TwoByteLettersRejected.cs` |
| `s3.put-object-tagging-checksum-algorithm-outside-enum-rejected` | `763441b` | ported | `S3/PutObjectTaggingChecksumAlgorithmOutsideEnumRejected.cs` |
| `s3.put-object-tagging-duplicate-key-on-a-noncurrent-version-rejected` | `5861b92` | ported | `S3/PutObjectTaggingDuplicateKeyOnANoncurrentVersionRejected.cs` |
| `s3.put-object-tagging-exact-duplicate-key-rejected` | `5861b92` | ported | `S3/PutObjectTaggingExactDuplicateKeyRejected.cs` |
| `s3.put-object-tagging-header-past-the-tag-length-limits-rejected-and-stores-no-object` | `5861b92` | ported | `S3/PutObjectTaggingHeaderPastTheTagLengthLimitsRejectedAndStoresNoObject.cs` |
| `s3.put-object-tagging-on-delete-marker-version-rejected` | `5861b92` | ported | `S3/PutObjectTaggingOnDeleteMarkerVersionRejected.cs` |
| `s3.put-object-tagging-value-over-256-unicode-characters-rejected` | `5861b92` | ported | `S3/PutObjectTaggingValueOver256UnicodeCharactersRejected.cs` |
| `s3.put-object-user-metadata-at-two-kib-stored-and-one-byte-more-rejected` | `f50b34c` | ported | `S3/PutObjectUserMetadataAtTwoKibStoredAndOneByteMoreRejected.cs` |
| `s3.put-object-with-a-malformed-content-md5-rejected` | `5861b92` | ported | `S3/PutObjectWithAMalformedContentMd5Rejected.cs` |
| `s3.put-object-with-a-wrong-md5-checksum-rejected-and-the-stored-object-kept` | `5861b92` | ported | `S3/PutObjectWithAWrongMd5ChecksumRejectedAndTheStoredObjectKept.cs` |
| `s3.put-object-with-a-wrong-xxhash3-checksum-rejected` | `5861b92` | ported | `S3/PutObjectWithAWrongXxhash3ChecksumRejected.cs` |
| `s3.put-object-with-only-one-lock-retention-header-rejected` | `5861b92` | ported | `S3/PutObjectWithOnlyOneLockRetentionHeaderRejected.cs` |
| `s3.put-object-without-a-checksum-into-a-default-retention-bucket-rejected` | `8105249` | ported | `S3/PutObjectWithoutAChecksumIntoADefaultRetentionBucketRejected.cs` |
| `s3.put-object-xxhash128-checksum-is-stored-and-served-back` | `5861b92` | ported | `S3/PutObjectXxhash128ChecksumIsStoredAndServedBack.cs` |
| `s3.put-object-xxhash64-checksum-is-stored-and-returned-on-every-read` | `5861b92` | ported | `S3/PutObjectXxhash64ChecksumIsStoredAndReturnedOnEveryRead.cs` |
| `s3.queue-notification-padded-event-name-and-empty-filter-rules-rejected` | `f50b34c` | ported | `S3/QueueNotificationPaddedEventNameAndEmptyFilterRulesRejected.cs` |
| `s3.quiet-delete-objects-with-a-mismatched-sha1-rejected-object-still-readable` | `5861b92` | ported | `S3/QuietDeleteObjectsWithAMismatchedSha1RejectedObjectStillReadable.cs` |
| `s3.range-read-byte-range` | `4df2823` | ported | `S3/RangeReadByteRange.cs` |
| `s3.range-read-middle` | `4df2823` | ported | `S3/RangeReadMiddle.cs` |
| `s3.range-read-open-end` | `4df2823` | ported | `S3/RangeReadOpenEnd.cs` |
| `s3.range-read-suffix` | `4df2823` | ported | `S3/RangeReadSuffix.cs` |
| `s3.range-read-unsatisfiable-rejected` | `4df2823` | ported | `S3/RangeReadUnsatisfiableRejected.cs` |
| `s3.ranged-get-with-checksum-mode-returns-the-range-without-the-object-checksum` | `5861b92` | ported | `S3/RangedGetWithChecksumModeReturnsTheRangeWithoutTheObjectChecksum.cs` |
| `s3.ranged-get-with-checksum-mode-serves-the-slice-without-the-whole-object-checksum` | `5861b92` | ported | `S3/RangedGetWithChecksumModeServesTheSliceWithoutTheWholeObjectChecksum.cs` |
| `s3.raw-plus-in-hand-signed-put-path-is-signed-and-stored-as-a-space` | `f50b34c` | ported | `S3/RawPlusInHandSignedPutPathIsSignedAndStoredAsASpace.cs` |
| `s3.reblocking-sse-c-keeps-existing-ssec-objects-readable` | `5861b92` | ported | `S3/ReblockingSseCKeepsExistingSsecObjectsReadable.cs` |
| `s3.recreate-owned-bucket-with-other-settings-rejected-and-settings-kept` | `f50b34c` | ported | `S3/RecreateOwnedBucketWithOtherSettingsRejectedAndSettingsKept.cs` |
| `s3.recreated-bucket-name-carries-nothing-from-the-deleted-bucket` | `5861b92` | ported | `S3/RecreatedBucketNameCarriesNothingFromTheDeletedBucket.cs` |
| `s3.recreated-bucket-name-inherits-nothing-from-the-deleted-bucket` | `5861b92` | ported | `S3/RecreatedBucketNameInheritsNothingFromTheDeletedBucket.cs` |
| `s3.recreated-bucket-version-id-from-the-deleted-bucket-rejected` | `5861b92` | ported | `S3/RecreatedBucketVersionIdFromTheDeletedBucketRejected.cs` |
| `s3.refused-chunked-overwrite-leaves-the-previous-object-whole` | `8105249` | ported | `S3/RefusedChunkedOverwriteLeavesThePreviousObjectWhole.cs` |
| `s3.rename-object-concurrent-idempotency` | `abd0811` | ported | `S3/RenameObjectConcurrentIdempotency.cs` |
| `s3.rename-object-destination-exists-rejected` | `abd0811` | ported | `S3/RenameObjectDestinationExistsRejected.cs` |
| `s3.rename-object-idempotency-mismatch` | `abd0811` | ported | `S3/RenameObjectIdempotencyMismatch.cs` |
| `s3.rename-object-idempotency-token` | `abd0811` | ported | `S3/RenameObjectIdempotencyToken.cs` |
| `s3.rename-object-idempotency-token-mismatch` | `abd0811` | ported | `S3/RenameObjectIdempotencyTokenMismatch.cs` |
| `s3.rename-object-keeps-source-encryption-after-bucket-default-changes` | `f50b34c` | ported | `S3/RenameObjectKeepsSourceEncryptionAfterBucketDefaultChanges.cs` |
| `s3.rename-object-keeps-the-last-modified-date-etag-and-checksum` | `5861b92` | ported | `S3/RenameObjectKeepsTheLastModifiedDateEtagAndChecksum.cs` |
| `s3.rename-object-key-over-1024-utf8-bytes-rejected` | `5861b92` | ported | `S3/RenameObjectKeyOver1024Utf8BytesRejected.cs` |
| `s3.rename-object-lifecycle` | `abd0811` | ported | `S3/RenameObjectLifecycle.cs` |
| `s3.rename-object-source-if-none-match-precondition-rejected` | `abd0811` | ported | `S3/RenameObjectSourceIfNoneMatchPreconditionRejected.cs` |
| `s3.rename-object-state-transition` | `abd0811` | ported | `S3/RenameObjectStateTransition.cs` |
| `s3.rename-object-to-key-ending-in-slash-rejected` | `5861b92` | ported | `S3/RenameObjectToKeyEndingInSlashRejected.cs` |
| `s3.rename-object-token-reused-for-another-source-rejected` | `763441b` | ported | `S3/RenameObjectTokenReusedForAnotherSourceRejected.cs` |
| `s3.replica-acl-set-directly-is-not-replicated-back-while-source-acl-updates-replicate` | `5861b92` | ported | `S3/ReplicaAclSetDirectlyIsNotReplicatedBackWhileSourceAclUpdatesReplicate.cs` |
| `s3.replica-of-a-legal-hold-object-keeps-the-hold-under-a-get-wildcard-role` | `5861b92` | ported | `S3/ReplicaOfALegalHoldObjectKeepsTheHoldUnderAGetWildcardRole.cs` |
| `s3.replica-storage-class-defaults-to-source-object-class` | `5861b92` | ported | `S3/ReplicaStorageClassDefaultsToSourceObjectClass.cs` |
| `s3.replication-and-filter-copies-only-objects-with-the-prefix-and-the-tag` | `5861b92` | ported | `S3/ReplicationAndFilterCopiesOnlyObjectsWithThePrefixAndTheTag.cs` |
| `s3.replication-and-prefix-with-tag-copies-only-objects-matching-both` | `5861b92` | ported | `S3/ReplicationAndPrefixWithTagCopiesOnlyObjectsMatchingBoth.cs` |
| `s3.replication-carries-a-later-tag-change-to-the-existing-replica` | `f50b34c` | ported | `S3/ReplicationCarriesALaterTagChangeToTheExistingReplica.cs` |
| `s3.replication-covers-the-eligible-prefix-only-and-withholds-the-delete-marker` | `4df2823` | ported | `S3/ReplicationCoversTheEligiblePrefixOnlyAndWithholdsTheDeleteMarker.cs` |
| `s3.replication-delete-marker-status-outside-enum-rejected` | `5861b92` | ported | `S3/ReplicationDeleteMarkerStatusOutsideEnumRejected.cs` |
| `s3.replication-destination-with-empty-account-rejected` | `5861b92` | ported | `S3/ReplicationDestinationWithEmptyAccountRejected.cs` |
| `s3.replication-duplicate-rule-id-negative-priority-and-non-replica-storage-classes-rejected` | `f50b34c` | ported | `S3/ReplicationDuplicateRuleIdNegativePriorityAndNonReplicaStorageClassesRejected.cs` |
| `s3.replication-filter-naming-prefix-and-tag-without-and-rejected` | `5861b92` | ported | `S3/ReplicationFilterNamingPrefixAndTagWithoutAndRejected.cs` |
| `s3.replication-filter-prefix-and-tag-outside-and-rejected` | `5861b92` | ported | `S3/ReplicationFilterPrefixAndTagOutsideAndRejected.cs` |
| `s3.replication-filter-rule-without-priority-rejected` | `5861b92` | ported | `S3/ReplicationFilterRuleWithoutPriorityRejected.cs` |
| `s3.replication-filter-with-two-prefixes-rejected` | `5861b92` | ported | `S3/ReplicationFilterWithTwoPrefixesRejected.cs` |
| `s3.replication-metrics-event-threshold-of-sixteen-minutes-rejected` | `5861b92` | ported | `S3/ReplicationMetricsEventThresholdOfSixteenMinutesRejected.cs` |
| `s3.replication-metrics-event-threshold-other-than-fifteen-minutes-rejected` | `5861b92` | ported | `S3/ReplicationMetricsEventThresholdOtherThanFifteenMinutesRejected.cs` |
| `s3.replication-metrics-threshold-without-replication-time-and-empty-bucket-arn-rejected` | `f50b34c` | ported | `S3/ReplicationMetricsThresholdWithoutReplicationTimeAndEmptyBucketArnRejected.cs` |
| `s3.replication-object-written-while-rule-disabled-stays-unreplicated` | `5861b92` | ported | `S3/ReplicationObjectWrittenWhileRuleDisabledStaysUnreplicated.cs` |
| `s3.replication-overlapping-rules-follow-the-higher-priority-rule` | `5861b92` | ported | `S3/ReplicationOverlappingRulesFollowTheHigherPriorityRule.cs` |
| `s3.replication-overlapping-rules-to-one-destination-follow-the-higher-priority` | `5861b92` | ported | `S3/ReplicationOverlappingRulesToOneDestinationFollowTheHigherPriority.cs` |
| `s3.replication-owner-override-rule-replicates-as-a-replica-of-the-same-version` | `5861b92` | ported | `S3/ReplicationOwnerOverrideRuleReplicatesAsAReplicaOfTheSameVersion.cs` |
| `s3.replication-owner-override-without-destination-account-rejected` | `5861b92` | ported | `S3/ReplicationOwnerOverrideWithoutDestinationAccountRejected.cs` |
| `s3.replication-owner-translation-without-account-rejected` | `5861b92` | ported | `S3/ReplicationOwnerTranslationWithoutAccountRejected.cs` |
| `s3.replication-prefix-filter-matches-keys-by-leading-characters-not-folders` | `5861b92` | ported | `S3/ReplicationPrefixFilterMatchesKeysByLeadingCharactersNotFolders.cs` |
| `s3.replication-prefix-rules-route-each-object-by-its-filter-whatever-the-priority` | `5861b92` | known gap: EmulatorBudget | `S3/ReplicationPrefixRulesRouteEachObjectByItsFilterWhateverThePriority.cs` |
| `s3.replication-replica-modifications-status-outside-enum-rejected` | `5861b92` | ported | `S3/ReplicationReplicaModificationsStatusOutsideEnumRejected.cs` |
| `s3.replication-rtc-empty-duration-containers-rejected-as-malformed` | `8105249` | ported | `S3/ReplicationRtcEmptyDurationContainersRejectedAsMalformed.cs` |
| `s3.replication-rule-copies-only-writes-made-after-it-is-enabled` | `5861b92` | ported | `S3/ReplicationRuleCopiesOnlyWritesMadeAfterItIsEnabled.cs` |
| `s3.replication-rule-empty-tag-key-rejected` | `5861b92` | ported | `S3/ReplicationRuleEmptyTagKeyRejected.cs` |
| `s3.replication-rule-id-with-non-ascii-characters-rejected` | `5861b92` | ported | `S3/ReplicationRuleIdWithNonAsciiCharactersRejected.cs` |
| `s3.replication-rule-level-prefix-copies-only-keys-beginning-with-it` | `5861b92` | ported | `S3/ReplicationRuleLevelPrefixCopiesOnlyKeysBeginningWithIt.cs` |
| `s3.replication-rule-resaved-enabled-replicates-the-next-put-but-not-the-earlier-one` | `5861b92` | ported | `S3/ReplicationRuleResavedEnabledReplicatesTheNextPutButNotTheEarlierOne.cs` |
| `s3.replication-rule-with-an-empty-owner-account-rejected-and-its-prefix-never-replicates` | `5861b92` | ported | `S3/ReplicationRuleWithAnEmptyOwnerAccountRejectedAndItsPrefixNeverReplicates.cs` |
| `s3.replication-rule-with-both-prefix-and-filter-rejected` | `5861b92` | ported | `S3/ReplicationRuleWithBothPrefixAndFilterRejected.cs` |
| `s3.replication-rule-with-status-disabled-withholds-objects-until-enabled` | `5861b92` | ported | `S3/ReplicationRuleWithStatusDisabledWithholdsObjectsUntilEnabled.cs` |
| `s3.replication-server-side-execution` | `4df2823` | ported | `S3/ReplicationServerSideExecution.cs` |
| `s3.replication-skips-sse-kms-objects-until-opted-in` | `5861b92` | not ported | KMS keys |
| `s3.replication-sse-kms-opt-in-without-replica-key-rejected` | `5861b92` | not ported | KMS keys |
| `s3.replication-tag-filter-selects-only-objects-carrying-every-tag-at-upload` | `5861b92` | ported | `S3/ReplicationTagFilterSelectsOnlyObjectsCarryingEveryTagAtUpload.cs` |
| `s3.replication-tag-filter-with-delete-marker-replication-enabled-rejected` | `5861b92` | ported | `S3/ReplicationTagFilterWithDeleteMarkerReplicationEnabledRejected.cs` |
| `s3.replication-time-control-with-metrics-disabled-rejected` | `5861b92` | ported | `S3/ReplicationTimeControlWithMetricsDisabledRejected.cs` |
| `s3.replication-time-control-without-metrics-event-threshold-rejected` | `5861b92` | ported | `S3/ReplicationTimeControlWithoutMetricsEventThresholdRejected.cs` |
| `s3.replication-time-enabled-with-metrics-disabled-rejected` | `5861b92` | ported | `S3/ReplicationTimeEnabledWithMetricsDisabledRejected.cs` |
| `s3.replication-time-minutes-other-than-fifteen-rejected` | `5861b92` | ported | `S3/ReplicationTimeMinutesOtherThanFifteenRejected.cs` |
| `s3.replication-time-of-sixteen-minutes-rejected` | `5861b92` | ported | `S3/ReplicationTimeOfSixteenMinutesRejected.cs` |
| `s3.replication-time-value-without-minutes-rejected` | `8105249` | ported | `S3/ReplicationTimeValueWithoutMinutesRejected.cs` |
| `s3.replication-time-without-minutes-rejected` | `5861b92` | ported | `S3/ReplicationTimeWithoutMinutesRejected.cs` |
| `s3.replication-time-without-status-rejected` | `5861b92` | ported | `S3/ReplicationTimeWithoutStatusRejected.cs` |
| `s3.replication-v1-overlapping-rule-prefixes-rejected` | `5861b92` | ported | `S3/ReplicationV1OverlappingRulePrefixesRejected.cs` |
| `s3.replication-v1-prefix-rule-replicates-objects-and-user-delete-markers` | `5861b92` | ported | `S3/ReplicationV1PrefixRuleReplicatesObjectsAndUserDeleteMarkers.cs` |
| `s3.replication-v1-rules-with-overlapping-prefixes-rejected` | `5861b92` | ported | `S3/ReplicationV1RulesWithOverlappingPrefixesRejected.cs` |
| `s3.replication-withholds-sse-kms-objects-until-kms-selection-enabled` | `f50b34c` | not ported | KMS keys |
| `s3.request-object-tag-condition-denies-tagged-upload-rejected` | `8105249` | ported | `S3/RequestObjectTagConditionDeniesTaggedUploadRejected.cs` |
| `s3.requester-pays-enforcement` | `4df2823` | ported | `S3/RequesterPaysEnforcement.cs` |
| `s3.resource-tag-scoped-put-object-into-a-bucket-tagged-otherwise-rejected-and-nothing-written` | `8105249` | ported | `S3/ResourceTagScopedPutObjectIntoABucketTaggedOtherwiseRejectedAndNothingWritten.cs` |
| `s3.restore-archived-object-active-tier-error` | `4df2823` | ported | `S3/RestoreArchivedObjectActiveTierError.cs` |
| `s3.restore-job-tier-outside-the-enum-rejected-while-expedited-restores` | `5861b92` | known gap: EmulatorBudget | `S3/RestoreJobTierOutsideTheEnumRejectedWhileExpeditedRestores.cs` |
| `s3.restore-object-archive-without-days-rejected` | `5861b92` | ported | `S3/RestoreObjectArchiveWithoutDaysRejected.cs` |
| `s3.restore-object-crc32-mismatch-rejected-and-no-restore-starts` | `5861b92` | ported | `S3/RestoreObjectCrc32MismatchRejectedAndNoRestoreStarts.cs` |
| `s3.restore-object-crc32c-mismatch-rejected-and-starts-no-restore` | `5861b92` | ported | `S3/RestoreObjectCrc32cMismatchRejectedAndStartsNoRestore.cs` |
| `s3.restore-object-duplicate-in-progress-rejected` | `4df2823` | ported | `S3/RestoreObjectDuplicateInProgressRejected.cs` |
| `s3.restore-object-glacier-transition` | `4df2823` | ported | `S3/RestoreObjectGlacierTransition.cs` |
| `s3.restore-object-on-standard-rejected` | `4df2823` | ported | `S3/RestoreObjectOnStandardRejected.cs` |
| `s3.restore-object-server-side-tier-transition` | `4df2823` | ported | `S3/RestoreObjectServerSideTierTransition.cs` |
| `s3.restore-object-sha1-request-checksum-leaves-the-stored-checksum-alone` | `5861b92` | ported | `S3/RestoreObjectSha1RequestChecksumLeavesTheStoredChecksumAlone.cs` |
| `s3.restore-object-sha256-body-mismatch-rejected-and-starts-no-restore` | `5861b92` | ported | `S3/RestoreObjectSha256BodyMismatchRejectedAndStartsNoRestore.cs` |
| `s3.restore-object-stale-xxhash3-digest-rejected-and-starts-no-restore` | `f50b34c` | ported | `S3/RestoreObjectStaleXxhash3DigestRejectedAndStartsNoRestore.cs` |
| `s3.restore-object-temporary-availability-window` | `4df2823` | ported | `S3/RestoreObjectTemporaryAvailabilityWindow.cs` |
| `s3.restore-object-tier-outside-enum-rejected` | `5861b92` | ported | `S3/RestoreObjectTierOutsideEnumRejected.cs` |
| `s3.restore-object-ttl-expiry-reverts` | `4df2823` | ported | `S3/RestoreObjectTtlExpiryReverts.cs` |
| `s3.restore-object-with-a-mismatched-md5-checksum-rejected` | `5861b92` | ported | `S3/RestoreObjectWithAMismatchedMd5ChecksumRejected.cs` |
| `s3.restore-object-without-a-tier-runs-at-the-standard-tier` | `5861b92` | ported | `S3/RestoreObjectWithoutATierRunsAtTheStandardTier.cs` |
| `s3.restore-object-without-an-integrity-header-is-accepted` | `8105249` | ported | `S3/RestoreObjectWithoutAnIntegrityHeaderIsAccepted.cs` |
| `s3.restore-object-wrong-crc64nvme-rejected-and-no-restore-starts` | `5861b92` | ported | `S3/RestoreObjectWrongCrc64nvmeRejectedAndNoRestoreStarts.cs` |
| `s3.restore-object-wrong-xxhash128-rejected-and-the-true-digest-starts-a-restore` | `f50b34c` | ported | `S3/RestoreObjectWrongXxhash128RejectedAndTheTrueDigestStartsARestore.cs` |
| `s3.restore-object-xxhash64-mismatch-rejected-and-matching-digest-starts-restore` | `f50b34c` | ported | `S3/RestoreObjectXxhash64MismatchRejectedAndMatchingDigestStartsRestore.cs` |
| `s3.restore-of-a-noncurrent-version-returns-no-elements-and-thaws-only-that-version` | `f50b34c` | known gap: EmulatorBudget | `S3/RestoreOfANoncurrentVersionReturnsNoElementsAndThawsOnlyThatVersion.cs` |
| `s3.restore-of-a-standard-noncurrent-version-rejected-beside-an-archived-current` | `f50b34c` | ported | `S3/RestoreOfAStandardNoncurrentVersionRejectedBesideAnArchivedCurrent.cs` |
| `s3.restore-reissued-with-fewer-days-shortens-expiry-from-now` | `5861b92` | known gap: EmulatorBudget | `S3/RestoreReissuedWithFewerDaysShortensExpiryFromNow.cs` |
| `s3.restore-status-in-listings-follows-the-restored-version` | `f50b34c` | ported | `S3/RestoreStatusInListingsFollowsTheRestoredVersion.cs` |
| `s3.restore-tier-upgrade-that-changes-days-rejected` | `5861b92` | ported | `S3/RestoreTierUpgradeThatChangesDaysRejected.cs` |
| `s3.restore-top-level-tier-rejected-for-an-archive-restore-even-when-listed` | `5861b92` | known gap: EmulatorBudget | `S3/RestoreTopLevelTierRejectedForAnArchiveRestoreEvenWhenListed.cs` |
| `s3.restored-copy-expiry-is-days-after-completion-rounded-up-to-utc-midnight` | `5861b92` | known gap: EmulatorBudget | `S3/RestoredCopyExpiryIsDaysAfterCompletionRoundedUpToUtcMidnight.cs` |
| `s3.s3-abort-uploads-initiated-before-a-cutoff-spares-newer-ones` | `5861b92` | ported | `S3/S3AbortUploadsInitiatedBeforeACutoffSparesNewerOnes.cs` |
| `s3.s3-analytics-export-config-reads-back-each-member-and-a-reput-replaces-it` | `5861b92` | ported | `S3/S3AnalyticsExportConfigReadsBackEachMemberAndAReputReplacesIt.cs` |
| `s3.s3-analytics-xacct-analysis-without-data-export-reads-back-empty` | `5861b92` | ported | `S3/S3AnalyticsXacctAnalysisWithoutDataExportReadsBackEmpty.cs` |
| `s3.s3-analytics-xacct-bucket-account-id-is-stored-without-validation` | `5861b92` | ported | `S3/S3AnalyticsXacctBucketAccountIdIsStoredWithoutValidation.cs` |
| `s3.s3-analytics-xacct-bucket-walk-finds-the-foreign-export-on-one-bucket` | `5861b92` | ported | `S3/S3AnalyticsXacctBucketWalkFindsTheForeignExportOnOneBucket.cs` |
| `s3.s3-analytics-xacct-deleting-the-foreign-arm-leaves-its-neighbours` | `5861b92` | ported | `S3/S3AnalyticsXacctDeletingTheForeignArmLeavesItsNeighbours.cs` |
| `s3.s3-analytics-xacct-destination-prefix-round-trips-only-when-set` | `5861b92` | ported | `S3/S3AnalyticsXacctDestinationPrefixRoundTripsOnlyWhenSet.cs` |
| `s3.s3-analytics-xacct-e2e-cross-account-exports-lifecycle` | `5861b92` | not ported | CloudFormation stacks |
| `s3.s3-analytics-xacct-filter-shapes-leave-the-export-destination-intact` | `5861b92` | ported | `S3/S3AnalyticsXacctFilterShapesLeaveTheExportDestinationIntact.cs` |
| `s3.s3-analytics-xacct-foreign-bucket-account-id-round-trips-verbatim` | `5861b92` | ported | `S3/S3AnalyticsXacctForeignBucketAccountIdRoundTripsVerbatim.cs` |
| `s3.s3-analytics-xacct-foreign-export-on-page-two-needs-the-continuation-token` | `5861b92` | ported | `S3/S3AnalyticsXacctForeignExportOnPageTwoNeedsTheContinuationToken.cs` |
| `s3.s3-analytics-xacct-foreign-regional-endpoint-reads-the-same-list` | `5861b92` | ported | `S3/S3AnalyticsXacctForeignRegionalEndpointReadsTheSameList.cs` |
| `s3.s3-analytics-xacct-get-per-id-matches-the-list-entry` | `5861b92` | ported | `S3/S3AnalyticsXacctGetPerIdMatchesTheListEntry.cs` |
| `s3.s3-analytics-xacct-get-rejected-for-an-unknown-configuration-id` | `5861b92` | ported | `S3/S3AnalyticsXacctGetRejectedForAnUnknownConfigurationId.cs` |
| `s3.s3-analytics-xacct-list-orders-by-id-not-by-write-order` | `5861b92` | ported | `S3/S3AnalyticsXacctListOrdersByIdNotByWriteOrder.cs` |
| `s3.s3-analytics-xacct-list-rejected-for-a-bucket-that-does-not-exist` | `5861b92` | ported | `S3/S3AnalyticsXacctListRejectedForABucketThatDoesNotExist.cs` |
| `s3.s3-analytics-xacct-list-rejected-for-a-malformed-continuation-token` | `5861b92` | ported | `S3/S3AnalyticsXacctListRejectedForAMalformedContinuationToken.cs` |
| `s3.s3-analytics-xacct-omitted-bucket-account-id-stays-absent` | `5861b92` | ported | `S3/S3AnalyticsXacctOmittedBucketAccountIdStaysAbsent.cs` |
| `s3.s3-analytics-xacct-only-put-validates-the-config-id-pattern` | `5861b92` | ported | `S3/S3AnalyticsXacctOnlyPutValidatesTheConfigIdPattern.cs` |
| `s3.s3-analytics-xacct-put-rejected-for-a-config-id-over-64-characters` | `5861b92` | ported | `S3/S3AnalyticsXacctPutRejectedForAConfigIdOver64Characters.cs` |
| `s3.s3-analytics-xacct-put-rejected-for-a-destination-that-is-not-an-arn` | `5861b92` | ported | `S3/S3AnalyticsXacctPutRejectedForADestinationThatIsNotAnArn.cs` |
| `s3.s3-analytics-xacct-put-rejected-for-a-filter-with-both-prefix-and-tag` | `5861b92` | ported | `S3/S3AnalyticsXacctPutRejectedForAFilterWithBothPrefixAndTag.cs` |
| `s3.s3-analytics-xacct-put-rejected-for-a-lowercase-export-format` | `5861b92` | ported | `S3/S3AnalyticsXacctPutRejectedForALowercaseExportFormat.cs` |
| `s3.s3-analytics-xacct-put-rejected-for-a-region-qualified-destination-arn` | `5861b92` | ported | `S3/S3AnalyticsXacctPutRejectedForARegionQualifiedDestinationArn.cs` |
| `s3.s3-analytics-xacct-put-rejected-for-an-empty-bucket-account-id` | `5861b92` | ported | `S3/S3AnalyticsXacctPutRejectedForAnEmptyBucketAccountId.cs` |
| `s3.s3-analytics-xacct-put-rejected-for-an-unsupported-output-schema-version` | `5861b92` | ported | `S3/S3AnalyticsXacctPutRejectedForAnUnsupportedOutputSchemaVersion.cs` |
| `s3.s3-analytics-xacct-put-rejected-past-one-thousand-configurations` | `5861b92` | ported | `S3/S3AnalyticsXacctPutRejectedPastOneThousandConfigurations.cs` |
| `s3.s3-analytics-xacct-put-rejected-when-the-document-id-differs` | `5861b92` | ported | `S3/S3AnalyticsXacctPutRejectedWhenTheDocumentIdDiffers.cs` |
| `s3.s3-analytics-xacct-put-with-a-foreign-expected-bucket-owner-denied-and-writes-nothing` | `5861b92` | ported | `S3/S3AnalyticsXacctPutWithAForeignExpectedBucketOwnerDeniedAndWritesNothing.cs` |
| `s3.s3-analytics-xacct-reput-without-the-account-replaces-rather-than-merges` | `5861b92` | ported | `S3/S3AnalyticsXacctReputWithoutTheAccountReplacesRatherThanMerges.cs` |
| `s3.s3-analytics-xacct-unconfigured-bucket-omits-the-list-key` | `5861b92` | ported | `S3/S3AnalyticsXacctUnconfiguredBucketOmitsTheListKey.cs` |
| `s3.s3-bucket-compare-e2e-structure-sizes-lifecycle` | `5861b92` | not ported | CloudFormation stacks |
| `s3.s3-bucket-hardening-config-round-trips-with-service-defaults` | `5861b92` | ported | `S3/S3BucketHardeningConfigRoundTripsWithServiceDefaults.cs` |
| `s3.s3-bucket-policy-with-an-unknown-s3-condition-key-rejected-malformed-policy` | `5861b92` | ported | `S3/S3BucketPolicyWithAnUnknownS3ConditionKeyRejectedMalformedPolicy.cs` |
| `s3.s3-bulk-delete-reports-per-key-results-after-prefix-move` | `5861b92` | ported | `S3/S3BulkDeleteReportsPerKeyResultsAfterPrefixMove.cs` |
| `s3.s3-chunked-upload-missing-decoded-content-length-rejected-object-absent` | `4df2823` | ported | `S3/S3ChunkedUploadMissingDecodedContentLengthRejectedObjectAbsent.cs` |
| `s3.s3-chunked-upload-trailer-checksum-mismatch-rejected-object-absent` | `4df2823` | ported | `S3/S3ChunkedUploadTrailerChecksumMismatchRejectedObjectAbsent.cs` |
| `s3.s3-chunked-upload-trailer-checksum-stores-object-and-checksum` | `4df2823` | ported | `S3/S3ChunkedUploadTrailerChecksumStoresObjectAndChecksum.cs` |
| `s3.s3-chunked-upload-trailer-name-mismatch-rejected-object-absent` | `4df2823` | ported | `S3/S3ChunkedUploadTrailerNameMismatchRejectedObjectAbsent.cs` |
| `s3.s3-chunked-upload-wrong-chunk-signature-rejected-object-absent` | `4df2823` | ported | `S3/S3ChunkedUploadWrongChunkSignatureRejectedObjectAbsent.cs` |
| `s3.s3-cli-list-query-and-summarize-match-sdk-listing` | `5861b92` | ported | `S3/S3CliListQueryAndSummarizeMatchSdkListing.cs` |
| `s3.s3-complete-multipart-with-a-wrong-full-object-checksum-is-rejected-and-no-object-exists` | `4df2823` | ported | `S3/S3CompleteMultipartWithAWrongFullObjectChecksumIsRejectedAndNoObjectExists.cs` |
| `s3.s3-concurrent-copy-while-the-source-is-being-deleted-never-yields-a-partial-object` | `4df2823` | ported | `S3/S3ConcurrentCopyWhileTheSourceIsBeingDeletedNeverYieldsAPartialObject.cs` |
| `s3.s3-conditional-precedence-and-lifecycle-headers-copy` | `4df2823` | ported | `S3/S3ConditionalPrecedenceAndLifecycleHeadersCopy.cs` |
| `s3.s3-conditional-precedence-and-lifecycle-headers-get` | `4df2823` | ported | `S3/S3ConditionalPrecedenceAndLifecycleHeadersGet.cs` |
| `s3.s3-conditional-precedence-and-lifecycle-headers-lifecycle-mpu` | `4df2823` | ported | `S3/S3ConditionalPrecedenceAndLifecycleHeadersLifecycleMpu.cs` |
| `s3.s3-conditional-precedence-and-lifecycle-headers-mpu-parts` | `4df2823` | ported | `S3/S3ConditionalPrecedenceAndLifecycleHeadersMpuParts.cs` |
| `s3.s3-copy-object-drops-the-website-redirect-location-unless-restated` | `5861b92` | ported | `S3/S3CopyObjectDropsTheWebsiteRedirectLocationUnlessRestated.cs` |
| `s3.s3-copy-object-from-typo-prefix-rejected-nosuchkey` | `5861b92` | ported | `S3/S3CopyObjectFromTypoPrefixRejectedNosuchkey.cs` |
| `s3.s3-copy-object-metadata-directive-replace-drops-prior-keys` | `5861b92` | ported | `S3/S3CopyObjectMetadataDirectiveReplaceDropsPriorKeys.cs` |
| `s3.s3-copy-object-source-if-match-mismatch-rejected` | `5861b92` | ported | `S3/S3CopyObjectSourceIfMatchMismatchRejected.cs` |
| `s3.s3-cross-bucket-copy-preserves-etag-and-size` | `5861b92` | ported | `S3/S3CrossBucketCopyPreservesEtagAndSize.cs` |
| `s3.s3-csv-cli-s3-cp-to-stdout-prints-the-csv-verbatim` | `5861b92` | ported | `S3/S3CsvCliS3CpToStdoutPrintsTheCsvVerbatim.cs` |
| `s3.s3-csv-conditional-get-if-match-is-evaluated-against-the-addressed-version` | `5861b92` | ported | `S3/S3CsvConditionalGetIfMatchIsEvaluatedAgainstTheAddressedVersion.cs` |
| `s3.s3-csv-copy-of-a-multipart-csv-is-a-single-part-object` | `5861b92` | ported | `S3/S3CsvCopyOfAMultipartCsvIsASinglePartObject.cs` |
| `s3.s3-csv-delete-marker-hides-the-tag-set-and-get-tagging-by-marker-version-rejected` | `5861b92` | ported | `S3/S3CsvDeleteMarkerHidesTheTagSetAndGetTaggingByMarkerVersionRejected.cs` |
| `s3.s3-csv-e2e-retrieve-csv-object-contents-lifecycle` | `5861b92` | not ported | CloudFormation stacks |
| `s3.s3-csv-estate-bucket-config-round-trips` | `5861b92` | ported | `S3/S3CsvEstateBucketConfigRoundTrips.cs` |
| `s3.s3-csv-explicit-deny-on-the-csv-key-denies-the-owner-but-not-other-keys` | `5861b92` | ported | `S3/S3CsvExplicitDenyOnTheCsvKeyDeniesTheOwnerButNotOtherKeys.cs` |
| `s3.s3-csv-flexible-checksums-round-trip-on-get-with-checksum-mode` | `5861b92` | ported | `S3/S3CsvFlexibleChecksumsRoundTripOnGetWithChecksumMode.cs` |
| `s3.s3-csv-get-and-head-with-a-malformed-version-id-rejected` | `5861b92` | ported | `S3/S3CsvGetAndHeadWithAMalformedVersionIdRejected.cs` |
| `s3.s3-csv-get-from-a-missing-bucket-rejected-no-such-bucket` | `5861b92` | ported | `S3/S3CsvGetFromAMissingBucketRejectedNoSuchBucket.cs` |
| `s3.s3-csv-get-if-match-on-a-stale-etag-rejected-precondition-failed` | `5861b92` | ported | `S3/S3CsvGetIfMatchOnAStaleEtagRejectedPreconditionFailed.cs` |
| `s3.s3-csv-get-if-none-match-on-the-current-etag-rejected-not-modified` | `5861b92` | ported | `S3/S3CsvGetIfNoneMatchOnTheCurrentEtagRejectedNotModified.cs` |
| `s3.s3-csv-get-if-unmodified-since-is-evaluated-against-the-addressed-version` | `5861b92` | ported | `S3/S3CsvGetIfUnmodifiedSinceIsEvaluatedAgainstTheAddressedVersion.cs` |
| `s3.s3-csv-get-object-range-on-a-noncurrent-version-reads-the-old-bytes` | `5861b92` | ported | `S3/S3CsvGetObjectRangeOnANoncurrentVersionReadsTheOldBytes.cs` |
| `s3.s3-csv-get-object-returns-the-seeded-csv-byte-for-byte` | `5861b92` | ported | `S3/S3CsvGetObjectReturnsTheSeededCsvByteForByte.cs` |
| `s3.s3-csv-get-object-tag-count-follows-the-object-tag-set` | `5861b92` | ported | `S3/S3CsvGetObjectTagCountFollowsTheObjectTagSet.cs` |
| `s3.s3-csv-get-of-a-missing-key-rejected-no-such-key` | `5861b92` | ported | `S3/S3CsvGetOfAMissingKeyRejectedNoSuchKey.cs` |
| `s3.s3-csv-get-part-number-past-a-single-part-object-rejected-invalid-part-number` | `5861b92` | ported | `S3/S3CsvGetPartNumberPastASinglePartObjectRejectedInvalidPartNumber.cs` |
| `s3.s3-csv-get-range-starting-at-the-object-size-rejected-invalid-range` | `5861b92` | ported | `S3/S3CsvGetRangeStartingAtTheObjectSizeRejectedInvalidRange.cs` |
| `s3.s3-csv-get-with-a-foreign-expected-bucket-owner-denied` | `5861b92` | ported | `S3/S3CsvGetWithAForeignExpectedBucketOwnerDenied.cs` |
| `s3.s3-csv-get-with-part-number-and-range-together-rejected-invalid-request` | `5861b92` | ported | `S3/S3CsvGetWithPartNumberAndRangeTogetherRejectedInvalidRequest.cs` |
| `s3.s3-csv-get-with-sse-c-headers-on-a-kms-object-rejected-invalid-request` | `5861b92` | ported | `S3/S3CsvGetWithSseCHeadersOnAKmsObjectRejectedInvalidRequest.cs` |
| `s3.s3-csv-multi-range-and-non-byte-units-are-ignored-for-the-whole-object` | `5861b92` | ported | `S3/S3CsvMultiRangeAndNonByteUnitsAreIgnoredForTheWholeObject.cs` |
| `s3.s3-csv-presigned-sigv2-url-for-an-sse-kms-object-rejected-invalid-argument` | `5861b92` | ported | `S3/S3CsvPresignedSigv2UrlForAnSseKmsObjectRejectedInvalidArgument.cs` |
| `s3.s3-csv-presigned-sigv4-get-url-serves-the-sse-kms-csv` | `5861b92` | ported | `S3/S3CsvPresignedSigv4GetUrlServesTheSseKmsCsv.cs` |
| `s3.s3-csv-range-starting-at-a-noncurrent-versions-size-rejected-though-satisfiable-on-the-current-object` | `5861b92` | ported | `S3/S3CsvRangeStartingAtANoncurrentVersionsSizeRejectedThoughSatisfiableOnTheCurrentObject.cs` |
| `s3.s3-csv-response-overrides-rewrite-headers-without-touching-stored-metadata` | `5861b92` | ported | `S3/S3CsvResponseOverridesRewriteHeadersWithoutTouchingStoredMetadata.cs` |
| `s3.s3-csv-sse-kms-etag-is-not-the-body-md5-while-sse-s3-etag-is` | `5861b92` | ported | `S3/S3CsvSseKmsEtagIsNotTheBodyMd5WhileSseS3EtagIs.cs` |
| `s3.s3-csv-sse-kms-object-reports-one-aws-managed-key-and-no-bucket-key` | `5861b92` | ported | `S3/S3CsvSseKmsObjectReportsOneAwsManagedKeyAndNoBucketKey.cs` |
| `s3.s3-csv-versioned-in-place-metadata-copy-mints-a-version-and-keeps-the-original` | `5861b92` | ported | `S3/S3CsvVersionedInPlaceMetadataCopyMintsAVersionAndKeepsTheOriginal.cs` |
| `s3.s3-csvcols-checksum-mode-get-of-a-noncurrent-version-returns-its-own-checksum` | `5861b92` | ported | `S3/S3CsvcolsChecksumModeGetOfANoncurrentVersionReturnsItsOwnChecksum.cs` |
| `s3.s3-csvcols-cli-s3-cp-to-stdout-matches-sdk-bytes` | `5861b92` | ported | `S3/S3CsvcolsCliS3CpToStdoutMatchesSdkBytes.cs` |
| `s3.s3-csvcols-cli-s3api-get-object-derives-the-same-columns` | `5861b92` | ported | `S3/S3CsvcolsCliS3apiGetObjectDerivesTheSameColumns.cs` |
| `s3.s3-csvcols-delete-marker-hides-latest-get-rejected-nosuchkey` | `5861b92` | ported | `S3/S3CsvcolsDeleteMarkerHidesLatestGetRejectedNosuchkey.cs` |
| `s3.s3-csvcols-delete-versioned-bucket-with-noncurrent-versions-rejected` | `5861b92` | ported | `S3/S3CsvcolsDeleteVersionedBucketWithNoncurrentVersionsRejected.cs` |
| `s3.s3-csvcols-e2e-download-identify-columns-lifecycle` | `5861b92` | not ported | CloudFormation stacks |
| `s3.s3-csvcols-enforce-ssl-policy-round-trips-and-is-not-public` | `5861b92` | ported | `S3/S3CsvcolsEnforceSslPolicyRoundTripsAndIsNotPublic.cs` |
| `s3.s3-csvcols-get-object-acl-of-a-delete-marker-version-rejected-method-not-allowed` | `5861b92` | ported | `S3/S3CsvcolsGetObjectAclOfADeleteMarkerVersionRejectedMethodNotAllowed.cs` |
| `s3.s3-csvcols-get-object-attributes-reports-size-unquoted-etag-and-standard-class` | `5861b92` | ported | `S3/S3CsvcolsGetObjectAttributesReportsSizeUnquotedEtagAndStandardClass.cs` |
| `s3.s3-csvcols-get-object-if-match-stale-etag-rejected` | `5861b92` | ported | `S3/S3CsvcolsGetObjectIfMatchStaleEtagRejected.cs` |
| `s3.s3-csvcols-get-object-if-none-match-evaluates-the-requested-version` | `5861b92` | ported | `S3/S3CsvcolsGetObjectIfNoneMatchEvaluatesTheRequestedVersion.cs` |
| `s3.s3-csvcols-get-object-malformed-version-id-rejected` | `5861b92` | ported | `S3/S3CsvcolsGetObjectMalformedVersionIdRejected.cs` |
| `s3.s3-csvcols-get-object-part-number-beyond-single-part-rejected` | `5861b92` | ported | `S3/S3CsvcolsGetObjectPartNumberBeyondSinglePartRejected.cs` |
| `s3.s3-csvcols-get-object-returns-a-bom-crlf-utf8-csv-and-its-charset-verbatim` | `5861b92` | ported | `S3/S3CsvcolsGetObjectReturnsABomCrlfUtf8CsvAndItsCharsetVerbatim.cs` |
| `s3.s3-csvcols-get-object-wrong-key-case-rejected` | `5861b92` | ported | `S3/S3CsvcolsGetObjectWrongKeyCaseRejected.cs` |
| `s3.s3-csvcols-hardened-bucket-versioning-encryption-and-bpa-round-trip` | `5861b92` | ported | `S3/S3CsvcolsHardenedBucketVersioningEncryptionAndBpaRoundTrip.cs` |
| `s3.s3-csvcols-head-object-conditional-headers-refuse-with-bare-status` | `5861b92` | ported | `S3/S3CsvcolsHeadObjectConditionalHeadersRefuseWithBareStatus.cs` |
| `s3.s3-csvcols-head-object-satisfiable-range-reports-only-the-range-length` | `5861b92` | ported | `S3/S3CsvcolsHeadObjectSatisfiableRangeReportsOnlyTheRangeLength.cs` |
| `s3.s3-csvcols-object-put-without-content-type-defaults-to-binary-octet-stream` | `5861b92` | ported | `S3/S3CsvcolsObjectPutWithoutContentTypeDefaultsToBinaryOctetStream.cs` |
| `s3.s3-csvcols-overwrite-latest-derives-new-duplicates-while-version-id-reads-original` | `5861b92` | ported | `S3/S3CsvcolsOverwriteLatestDerivesNewDuplicatesWhileVersionIdReadsOriginal.cs` |
| `s3.s3-csvcols-public-read-policy-rejected-by-block-public-policy` | `5861b92` | ported | `S3/S3CsvcolsPublicReadPolicyRejectedByBlockPublicPolicy.cs` |
| `s3.s3-csvcols-ranged-get-of-a-noncurrent-version-clamps-to-that-versions-size` | `5861b92` | ported | `S3/S3CsvcolsRangedGetOfANoncurrentVersionClampsToThatVersionsSize.cs` |
| `s3.s3-csvcols-ranged-get-returns-only-the-header-line` | `5861b92` | ported | `S3/S3CsvcolsRangedGetReturnsOnlyTheHeaderLine.cs` |
| `s3.s3-csvcols-reput-over-a-delete-marker-demotes-the-marker-to-noncurrent` | `5861b92` | ported | `S3/S3CsvcolsReputOverADeleteMarkerDemotesTheMarkerToNoncurrent.cs` |
| `s3.s3-csvcols-reseeding-identical-bytes-adds-a-version-with-the-same-etag` | `5861b92` | ported | `S3/S3CsvcolsReseedingIdenticalBytesAddsAVersionWithTheSameEtag.cs` |
| `s3.s3-csvcols-transfer-download-fileobj-matches-get-object-bytes` | `5861b92` | ported | `S3/S3CsvcolsTransferDownloadFileobjMatchesGetObjectBytes.cs` |
| `s3.s3-csvcols-versioning-status-values-rejected` | `5861b92` | ported | `S3/S3CsvcolsVersioningStatusValuesRejected.cs` |
| `s3.s3-default-encryption-change-applies-only-to-objects-written-after-it` | `5861b92` | ported | `S3/S3DefaultEncryptionChangeAppliesOnlyToObjectsWrittenAfterIt.cs` |
| `s3.s3-delete-marker-hides-the-object-while-the-version-still-returns-its-bytes` | `4df2823` | ported | `S3/S3DeleteMarkerHidesTheObjectWhileTheVersionStillReturnsItsBytes.cs` |
| `s3.s3-delete-object-tagging-clears-only-the-addressed-version-tag-set` | `4df2823` | ported | `S3/S3DeleteObjectTaggingClearsOnlyTheAddressedVersionTagSet.cs` |
| `s3.s3-delete-object-with-a-stale-if-match-etag-is-refused-and-the-object-survives` | `4df2823` | ported | `S3/S3DeleteObjectWithAStaleIfMatchEtagIsRefusedAndTheObjectSurvives.cs` |
| `s3.s3-delete-objects-batch` | `4df2823` | ported | `S3/S3DeleteObjectsBatch.cs` |
| `s3.s3-delete-objects-reports-every-requested-key-version-pair-exactly-once` | `4df2823` | ported | `S3/S3DeleteObjectsReportsEveryRequestedKeyVersionPairExactlyOnce.cs` |
| `s3.s3-deleting-a-prefix-named-key-leaves-the-objects-under-it` | `5861b92` | ported | `S3/S3DeletingAPrefixNamedKeyLeavesTheObjectsUnderIt.cs` |
| `s3.s3-directory-delete-object-if-match-size-on-an-absent-key-rejected` | `5861b92` | ported | `S3/S3DirectoryDeleteObjectIfMatchSizeOnAnAbsentKeyRejected.cs` |
| `s3.s3-directory-delete-objects-size-mismatch-fails-only-that-key` | `5861b92` | ported | `S3/S3DirectoryDeleteObjectsSizeMismatchFailsOnlyThatKey.cs` |
| `s3.s3-enforce-tls-deny-policy-round-trips-as-json` | `5861b92` | ported | `S3/S3EnforceTlsDenyPolicyRoundTripsAsJson.cs` |
| `s3.s3-eu-location-constraint-reads-back-as-eu-while-listing-names-eu-west-1` | `5861b92` | ported | `S3/S3EuLocationConstraintReadsBackAsEuWhileListingNamesEuWest1.cs` |
| `s3.s3-express-append-produces-the-exact-concatenation-of-three-offset-writes` | `abd0811` | ported | `S3/S3ExpressAppendProducesTheExactConcatenationOfThreeOffsetWrites.cs` |
| `s3.s3-full-object-crc64nvme-over-multipart-equals-the-whole-object-checksum` | `4df2823` | ported | `S3/S3FullObjectCrc64nvmeOverMultipartEqualsTheWholeObjectChecksum.cs` |
| `s3.s3-general-purpose-delete-object-if-match-size-rejected` | `5861b92` | ported | `S3/S3GeneralPurposeDeleteObjectIfMatchSizeRejected.cs` |
| `s3.s3-get-object-attributes-reports-size-and-unquoted-etag` | `5861b92` | ported | `S3/S3GetObjectAttributesReportsSizeAndUnquotedEtag.cs` |
| `s3.s3-get-object-if-match-foreign-etag-rejected-precondition-failed` | `5861b92` | ported | `S3/S3GetObjectIfMatchForeignEtagRejectedPreconditionFailed.cs` |
| `s3.s3-head-object-reflects-bucket-default-encryption-and-version` | `5861b92` | ported | `S3/S3HeadObjectReflectsBucketDefaultEncryptionAndVersion.cs` |
| `s3.s3-head-object-sibling-bucket-folder-key-rejected-not-found` | `5861b92` | ported | `S3/S3HeadObjectSiblingBucketFolderKeyRejectedNotFound.cs` |
| `s3.s3-identical-reupload-keeps-two-versions-one-listing` | `5861b92` | ported | `S3/S3IdenticalReuploadKeepsTwoVersionsOneListing.cs` |
| `s3.s3-if-none-match-star-put-is-atomic-across-a-delete-marker` | `4df2823` | ported | `S3/S3IfNoneMatchStarPutIsAtomicAcrossADeleteMarker.cs` |
| `s3.s3-inventory-absent-configuration-list-key-omitted` | `5861b92` | ported | `S3/S3InventoryAbsentConfigurationListKeyOmitted.cs` |
| `s3.s3-inventory-configuration-reads-identically-through-a-foreign-regional-endpoint` | `5861b92` | ported | `S3/S3InventoryConfigurationReadsIdenticallyThroughAForeignRegionalEndpoint.cs` |
| `s3.s3-inventory-delete-removes-the-id-only-from-the-addressed-bucket` | `5861b92` | ported | `S3/S3InventoryDeleteRemovesTheIdOnlyFromTheAddressedBucket.cs` |
| `s3.s3-inventory-destination-account-id-is-stored-without-validation` | `5861b92` | ported | `S3/S3InventoryDestinationAccountIdIsStoredWithoutValidation.cs` |
| `s3.s3-inventory-destination-encryption-and-columnar-formats-read-back-per-configuration` | `f50b34c` | ported | `S3/S3InventoryDestinationEncryptionAndColumnarFormatsReadBackPerConfiguration.cs` |
| `s3.s3-inventory-destination-prefix-is-stored-verbatim-without-a-trailing-slash` | `5861b92` | ported | `S3/S3InventoryDestinationPrefixIsStoredVerbatimWithoutATrailingSlash.cs` |
| `s3.s3-inventory-e2e-configs-with-prefix-lifecycle` | `5861b92` | not ported | CloudFormation stacks |
| `s3.s3-inventory-filter-prefix-selects-the-same-objects-as-a-prefix-listing` | `5861b92` | ported | `S3/S3InventoryFilterPrefixSelectsTheSameObjectsAsAPrefixListing.cs` |
| `s3.s3-inventory-get-per-id-matches-the-list-entry` | `5861b92` | ported | `S3/S3InventoryGetPerIdMatchesTheListEntry.cs` |
| `s3.s3-inventory-get-rejected-for-an-unknown-configuration-id` | `5861b92` | ported | `S3/S3InventoryGetRejectedForAnUnknownConfigurationId.cs` |
| `s3.s3-inventory-is-enabled-round-trips-as-a-boolean` | `5861b92` | ported | `S3/S3InventoryIsEnabledRoundTripsAsABoolean.cs` |
| `s3.s3-inventory-list-errors-for-a-continuation-token-from-another-bucket` | `5861b92` | ported | `S3/S3InventoryListErrorsForAContinuationTokenFromAnotherBucket.cs` |
| `s3.s3-inventory-list-truncates-at-one-hundred-and-the-token-returns-the-rest` | `5861b92` | ported | `S3/S3InventoryListTruncatesAtOneHundredAndTheTokenReturnsTheRest.cs` |
| `s3.s3-inventory-omitted-destination-prefix-stays-absent` | `5861b92` | ported | `S3/S3InventoryOmittedDestinationPrefixStaysAbsent.cs` |
| `s3.s3-inventory-optional-fields-omission-stays-absent` | `5861b92` | ported | `S3/S3InventoryOptionalFieldsOmissionStaysAbsent.cs` |
| `s3.s3-inventory-put-rejected-for-an-unsupported-schedule-frequency` | `5861b92` | ported | `S3/S3InventoryPutRejectedForAnUnsupportedScheduleFrequency.cs` |
| `s3.s3-inventory-put-rejected-when-the-document-id-differs-from-the-parameter` | `5861b92` | ported | `S3/S3InventoryPutRejectedWhenTheDocumentIdDiffersFromTheParameter.cs` |
| `s3.s3-inventory-put-replaces-rather-than-merges-the-configuration` | `5861b92` | ported | `S3/S3InventoryPutReplacesRatherThanMergesTheConfiguration.cs` |
| `s3.s3-inventory-repeated-put-of-one-id-does-not-grow-the-list` | `5861b92` | ported | `S3/S3InventoryRepeatedPutOfOneIdDoesNotGrowTheList.cs` |
| `s3.s3-inventory-schedule-and-included-object-versions-round-trip` | `5861b92` | ported | `S3/S3InventoryScheduleAndIncludedObjectVersionsRoundTrip.cs` |
| `s3.s3-inventory-source-filter-prefix-is-not-the-destination-prefix` | `5861b92` | ported | `S3/S3InventorySourceFilterPrefixIsNotTheDestinationPrefix.cs` |
| `s3.s3-itc-and-filter-of-prefix-and-tag-round-trips-with-both-archive-tiers` | `5861b92` | ported | `S3/S3ItcAndFilterOfPrefixAndTagRoundTripsWithBothArchiveTiers.cs` |
| `s3.s3-itc-bucket-walk-selects-exactly-the-unconfigured-numbered-buckets` | `5861b92` | ported | `S3/S3ItcBucketWalkSelectsExactlyTheUnconfiguredNumberedBuckets.cs` |
| `s3.s3-itc-cli-lexical-bucket-number-query-keeps-only-names-with-a-digit-after-the-stem` | `5861b92` | ported | `S3/S3ItcCliLexicalBucketNumberQueryKeepsOnlyNamesWithADigitAfterTheStem.cs` |
| `s3.s3-itc-copy-in-place-moves-an-object-into-and-out-of-intelligent-tiering` | `5861b92` | ported | `S3/S3ItcCopyInPlaceMovesAnObjectIntoAndOutOfIntelligentTiering.cs` |
| `s3.s3-itc-deleting-the-last-configuration-omits-the-list-key-again` | `5861b92` | ported | `S3/S3ItcDeletingTheLastConfigurationOmitsTheListKeyAgain.cs` |
| `s3.s3-itc-disabled-configuration-deep-archive-days-above-730-rejected` | `5861b92` | ported | `S3/S3ItcDisabledConfigurationDeepArchiveDaysAbove730Rejected.cs` |
| `s3.s3-itc-e2e-numbered-buckets-missing-tiering-lifecycle` | `5861b92` | not ported | CloudFormation stacks |
| `s3.s3-itc-get-and-delete-rejected-for-a-never-configured-bucket` | `5861b92` | ported | `S3/S3ItcGetAndDeleteRejectedForANeverConfiguredBucket.cs` |
| `s3.s3-itc-get-and-delete-rejected-for-an-unknown-configuration-id` | `5861b92` | ported | `S3/S3ItcGetAndDeleteRejectedForAnUnknownConfigurationId.cs` |
| `s3.s3-itc-get-per-id-matches-each-list-entry` | `5861b92` | ported | `S3/S3ItcGetPerIdMatchesEachListEntry.cs` |
| `s3.s3-itc-lifecycle-transition-and-metrics-configuration-create-no-tiering-configuration` | `5861b92` | ported | `S3/S3ItcLifecycleTransitionAndMetricsConfigurationCreateNoTieringConfiguration.cs` |
| `s3.s3-itc-list-orders-entries-by-id-not-by-write-order` | `5861b92` | ported | `S3/S3ItcListOrdersEntriesByIdNotByWriteOrder.cs` |
| `s3.s3-itc-list-pages-at-one-hundred-and-follows-the-continuation-token` | `5861b92` | ported | `S3/S3ItcListPagesAtOneHundredAndFollowsTheContinuationToken.cs` |
| `s3.s3-itc-list-rejected-for-a-bucket-that-does-not-exist` | `5861b92` | ported | `S3/S3ItcListRejectedForABucketThatDoesNotExist.cs` |
| `s3.s3-itc-list-rejected-for-a-malformed-continuation-token` | `5861b92` | ported | `S3/S3ItcListRejectedForAMalformedContinuationToken.cs` |
| `s3.s3-itc-omitted-filter-stays-absent-on-get-and-list` | `5861b92` | ported | `S3/S3ItcOmittedFilterStaysAbsentOnGetAndList.cs` |
| `s3.s3-itc-put-rejected-for-a-config-id-over-sixty-four-characters` | `5861b92` | ported | `S3/S3ItcPutRejectedForAConfigIdOverSixtyFourCharacters.cs` |
| `s3.s3-itc-put-rejected-for-a-duplicate-access-tier` | `5861b92` | ported | `S3/S3ItcPutRejectedForADuplicateAccessTier.cs` |
| `s3.s3-itc-put-rejected-for-an-and-filter-with-a-single-element` | `5861b92` | ported | `S3/S3ItcPutRejectedForAnAndFilterWithASingleElement.cs` |
| `s3.s3-itc-put-rejected-for-an-empty-filter-prefix` | `5861b92` | ported | `S3/S3ItcPutRejectedForAnEmptyFilterPrefix.cs` |
| `s3.s3-itc-put-rejected-for-archive-access-days-below-ninety` | `5861b92` | ported | `S3/S3ItcPutRejectedForArchiveAccessDaysBelowNinety.cs` |
| `s3.s3-itc-put-rejected-for-duplicate-tag-keys-in-an-and-filter` | `5861b92` | ported | `S3/S3ItcPutRejectedForDuplicateTagKeysInAnAndFilter.cs` |
| `s3.s3-itc-put-rejected-for-tier-days-above-seven-hundred-thirty` | `5861b92` | ported | `S3/S3ItcPutRejectedForTierDaysAboveSevenHundredThirty.cs` |
| `s3.s3-itc-put-rejected-past-one-thousand-configurations` | `5861b92` | ported | `S3/S3ItcPutRejectedPastOneThousandConfigurations.cs` |
| `s3.s3-itc-put-rejected-when-deep-archive-days-do-not-exceed-archive-days` | `5861b92` | ported | `S3/S3ItcPutRejectedWhenDeepArchiveDaysDoNotExceedArchiveDays.cs` |
| `s3.s3-itc-put-rejected-when-the-document-id-differs-from-the-query-id` | `5861b92` | ported | `S3/S3ItcPutRejectedWhenTheDocumentIdDiffersFromTheQueryId.cs` |
| `s3.s3-itc-put-replaces-rather-than-merges-the-document` | `5861b92` | ported | `S3/S3ItcPutReplacesRatherThanMergesTheDocument.cs` |
| `s3.s3-itc-restore-rejected-for-an-object-in-the-frequent-access-tier` | `5861b92` | ported | `S3/S3ItcRestoreRejectedForAnObjectInTheFrequentAccessTier.cs` |
| `s3.s3-itc-single-tag-filter-round-trips-as-filter-tag` | `5861b92` | ported | `S3/S3ItcSingleTagFilterRoundTripsAsFilterTag.cs` |
| `s3.s3-itc-unconfigured-bucket-omits-the-list-key` | `5861b92` | ported | `S3/S3ItcUnconfiguredBucketOmitsTheListKey.cs` |
| `s3.s3-lcp-abort-multipart-with-tag-filter-rejected` | `5861b92` | ported | `S3/S3LcpAbortMultipartWithTagFilterRejected.cs` |
| `s3.s3-lcp-and-filter-with-a-single-predicate-rejected` | `5861b92` | ported | `S3/S3LcpAndFilterWithASinglePredicateRejected.cs` |
| `s3.s3-lcp-cdk-six-rule-configuration-round-trips` | `5861b92` | ported | `S3/S3LcpCdkSixRuleConfigurationRoundTrips.cs` |
| `s3.s3-lcp-cli-exit-status-classifies-buckets-with-and-without-a-policy` | `5861b92` | ported | `S3/S3LcpCliExitStatusClassifiesBucketsWithAndWithoutAPolicy.cs` |
| `s3.s3-lcp-disabled-only-configuration-still-reads-back` | `5861b92` | ported | `S3/S3LcpDisabledOnlyConfigurationStillReadsBack.cs` |
| `s3.s3-lcp-disabled-rule-stamps-no-expiration-until-enabled` | `5861b92` | ported | `S3/S3LcpDisabledRuleStampsNoExpirationUntilEnabled.cs` |
| `s3.s3-lcp-duplicate-rule-ids-rejected` | `5861b92` | ported | `S3/S3LcpDuplicateRuleIdsRejected.cs` |
| `s3.s3-lcp-empty-rule-list-rejected` | `5861b92` | ported | `S3/S3LcpEmptyRuleListRejected.cs` |
| `s3.s3-lcp-expiration-header-follows-tag-and-size-filters` | `5861b92` | ported | `S3/S3LcpExpirationHeaderFollowsTagAndSizeFilters.cs` |
| `s3.s3-lcp-expiration-not-after-transition-rejected` | `5861b92` | ported | `S3/S3LcpExpirationNotAfterTransitionRejected.cs` |
| `s3.s3-lcp-expiration-of-zero-days-rejected` | `5861b92` | ported | `S3/S3LcpExpirationOfZeroDaysRejected.cs` |
| `s3.s3-lcp-expired-object-delete-marker-with-tag-filter-rejected` | `5861b92` | ported | `S3/S3LcpExpiredObjectDeleteMarkerWithTagFilterRejected.cs` |
| `s3.s3-lcp-get-lifecycle-on-a-bucket-without-one-rejected` | `5861b92` | ported | `S3/S3LcpGetLifecycleOnABucketWithoutOneRejected.cs` |
| `s3.s3-lcp-glacier-transition-before-onezone-ia-rejected` | `5861b92` | ported | `S3/S3LcpGlacierTransitionBeforeOnezoneIaRejected.cs` |
| `s3.s3-lcp-legacy-rule-prefix-round-trips-without-a-filter` | `5861b92` | ported | `S3/S3LcpLegacyRulePrefixRoundTripsWithoutAFilter.cs` |
| `s3.s3-lcp-list-buckets-prefix-pages-with-max-buckets` | `5861b92` | ported | `S3/S3LcpListBucketsPrefixPagesWithMaxBuckets.cs` |
| `s3.s3-lcp-more-than-1000-rules-rejected` | `5861b92` | ported | `S3/S3LcpMoreThan1000RulesRejected.cs` |
| `s3.s3-lcp-noncurrent-glacier-within-thirty-days-of-standard-ia-rejected` | `5861b92` | ported | `S3/S3LcpNoncurrentGlacierWithinThirtyDaysOfStandardIaRejected.cs` |
| `s3.s3-lcp-noncurrent-version-transition-to-standard-storage-class-rejected` | `5861b92` | ported | `S3/S3LcpNoncurrentVersionTransitionToStandardStorageClassRejected.cs` |
| `s3.s3-lcp-object-expiration-header-names-the-earliest-matching-rule` | `5861b92` | ported | `S3/S3LcpObjectExpirationHeaderNamesTheEarliestMatchingRule.cs` |
| `s3.s3-lcp-omitted-rule-ids-are-generated-distinct-and-stable` | `5861b92` | ported | `S3/S3LcpOmittedRuleIdsAreGeneratedDistinctAndStable.cs` |
| `s3.s3-lcp-put-replaces-the-whole-configuration-and-delete-is-idempotent` | `5861b92` | ported | `S3/S3LcpPutReplacesTheWholeConfigurationAndDeleteIsIdempotent.cs` |
| `s3.s3-lcp-rejects-inverted-or-equal-object-size-range` | `4df2823` | ported | `S3/S3LcpRejectsInvertedOrEqualObjectSizeRange.cs` |
| `s3.s3-lcp-rule-and-filter-prefix-together-rejected` | `5861b92` | ported | `S3/S3LcpRuleAndFilterPrefixTogetherRejected.cs` |
| `s3.s3-lcp-rule-id-over-255-characters-rejected` | `5861b92` | ported | `S3/S3LcpRuleIdOver255CharactersRejected.cs` |
| `s3.s3-lcp-rule-without-an-action-rejected` | `5861b92` | ported | `S3/S3LcpRuleWithoutAnActionRejected.cs` |
| `s3.s3-lcp-short-transition-days-accepted-and-round-trip` | `5861b92` | ported | `S3/S3LcpShortTransitionDaysAcceptedAndRoundTrip.cs` |
| `s3.s3-lcp-solve-predicate-selects-only-non-excluded-lifecycle-buckets` | `5861b92` | ported | `S3/S3LcpSolvePredicateSelectsOnlyNonExcludedLifecycleBuckets.cs` |
| `s3.s3-lcp-transition-date-off-midnight-rejected` | `5861b92` | ported | `S3/S3LcpTransitionDateOffMidnightRejected.cs` |
| `s3.s3-lcp-transition-default-minimum-object-size-reverts-to-default-when-a-later-put-omits-it` | `5861b92` | ported | `S3/S3LcpTransitionDefaultMinimumObjectSizeRevertsToDefaultWhenALaterPutOmitsIt.cs` |
| `s3.s3-lifecycle-empty-prefix-filter-stamps-every-key-until-a-prefix-narrows-it` | `5861b92` | ported | `S3/S3LifecycleEmptyPrefixFilterStampsEveryKeyUntilAPrefixNarrowsIt.cs` |
| `s3.s3-lifecycle-filter-shapes-round-trip-as-submitted` | `5861b92` | ported | `S3/S3LifecycleFilterShapesRoundTripAsSubmitted.cs` |
| `s3.s3-lifecycle-prefix-rule-stamps-expiration-only-on-keys-under-its-prefix` | `5861b92` | ported | `S3/S3LifecyclePrefixRuleStampsExpirationOnlyOnKeysUnderItsPrefix.cs` |
| `s3.s3-lifecycle-size-bounds-side-by-side-without-and-rejected` | `5861b92` | ported | `S3/S3LifecycleSizeBoundsSideBySideWithoutAndRejected.cs` |
| `s3.s3-lifecycle-size-range-excludes-objects-at-its-bounds` | `5861b92` | ported | `S3/S3LifecycleSizeRangeExcludesObjectsAtItsBounds.cs` |
| `s3.s3-lifecycle-tag-abort-incomplete-multipart-with-a-tag-filter-rejected` | `5861b92` | ported | `S3/S3LifecycleTagAbortIncompleteMultipartWithATagFilterRejected.cs` |
| `s3.s3-lifecycle-tag-and-filter-with-prefix-and-two-tags-round-trips` | `5861b92` | ported | `S3/S3LifecycleTagAndFilterWithPrefixAndTwoTagsRoundTrips.cs` |
| `s3.s3-lifecycle-tag-and-tags-stamp-only-objects-carrying-every-tag` | `5861b92` | ported | `S3/S3LifecycleTagAndTagsStampOnlyObjectsCarryingEveryTag.cs` |
| `s3.s3-lifecycle-tag-and-with-a-lone-tag-rejected-while-an-empty-prefix-validates-it` | `5861b92` | ported | `S3/S3LifecycleTagAndWithALoneTagRejectedWhileAnEmptyPrefixValidatesIt.cs` |
| `s3.s3-lifecycle-tag-bucket-walk-finds-only-the-bucket-with-a-tag-filtered-expiration` | `5861b92` | ported | `S3/S3LifecycleTagBucketWalkFindsOnlyTheBucketWithATagFilteredExpiration.cs` |
| `s3.s3-lifecycle-tag-cli-upstream-query-selects-the-tag-filtered-expiration-rules` | `5861b92` | ported | `S3/S3LifecycleTagCliUpstreamQuerySelectsTheTagFilteredExpirationRules.cs` |
| `s3.s3-lifecycle-tag-disabled-rule-stamps-nothing-while-its-enabled-twin-does` | `5861b92` | ported | `S3/S3LifecycleTagDisabledRuleStampsNothingWhileItsEnabledTwinDoes.cs` |
| `s3.s3-lifecycle-tag-duplicate-rule-ids-rejected` | `5861b92` | ported | `S3/S3LifecycleTagDuplicateRuleIdsRejected.cs` |
| `s3.s3-lifecycle-tag-duplicate-tag-keys-in-and-rejected` | `5861b92` | ported | `S3/S3LifecycleTagDuplicateTagKeysInAndRejected.cs` |
| `s3.s3-lifecycle-tag-e2e-tag-filter-expiration-lifecycle` | `5861b92` | not ported | CloudFormation stacks |
| `s3.s3-lifecycle-tag-empty-tag-value-round-trips-and-matches-only-an-empty-object-tag` | `5861b92` | ported | `S3/S3LifecycleTagEmptyTagValueRoundTripsAndMatchesOnlyAnEmptyObjectTag.cs` |
| `s3.s3-lifecycle-tag-expiration-date-off-midnight-rejected` | `5861b92` | ported | `S3/S3LifecycleTagExpirationDateOffMidnightRejected.cs` |
| `s3.s3-lifecycle-tag-expiration-header-stamps-only-objects-carrying-the-tag` | `5861b92` | ported | `S3/S3LifecycleTagExpirationHeaderStampsOnlyObjectsCarryingTheTag.cs` |
| `s3.s3-lifecycle-tag-expired-object-delete-marker-with-a-tag-filter-rejected` | `5861b92` | ported | `S3/S3LifecycleTagExpiredObjectDeleteMarkerWithATagFilterRejected.cs` |
| `s3.s3-lifecycle-tag-expiry-date-is-upload-day-plus-days-rounded-to-the-next-utc-midnight` | `5861b92` | ported | `S3/S3LifecycleTagExpiryDateIsUploadDayPlusDaysRoundedToTheNextUtcMidnight.cs` |
| `s3.s3-lifecycle-tag-filter-with-tag-and-prefix-side-by-side-rejected` | `5861b92` | ported | `S3/S3LifecycleTagFilterWithTagAndPrefixSideBySideRejected.cs` |
| `s3.s3-lifecycle-tag-get-rejected-once-the-configuration-is-deleted` | `5861b92` | ported | `S3/S3LifecycleTagGetRejectedOnceTheConfigurationIsDeleted.cs` |
| `s3.s3-lifecycle-tag-legacy-prefix-rule-beside-a-filter-rule-rejected` | `5861b92` | ported | `S3/S3LifecycleTagLegacyPrefixRuleBesideAFilterRuleRejected.cs` |
| `s3.s3-lifecycle-tag-more-than-one-thousand-rules-rejected` | `5861b92` | ported | `S3/S3LifecycleTagMoreThanOneThousandRulesRejected.cs` |
| `s3.s3-lifecycle-tag-non-positive-expiration-days-rejected` | `5861b92` | ported | `S3/S3LifecycleTagNonPositiveExpirationDaysRejected.cs` |
| `s3.s3-lifecycle-tag-omitted-rule-id-is-generated-unique-and-stable` | `5861b92` | ported | `S3/S3LifecycleTagOmittedRuleIdIsGeneratedUniqueAndStable.cs` |
| `s3.s3-lifecycle-tag-overlapping-tag-rules-stamp-the-earliest-expiry` | `5861b92` | ported | `S3/S3LifecycleTagOverlappingTagRulesStampTheEarliestExpiry.cs` |
| `s3.s3-lifecycle-tag-put-and-copy-responses-carry-the-expiration-of-a-tagged-object` | `5861b92` | ported | `S3/S3LifecycleTagPutAndCopyResponsesCarryTheExpirationOfATaggedObject.cs` |
| `s3.s3-lifecycle-tag-put-replaces-rather-than-merges-the-rule-set` | `5861b92` | ported | `S3/S3LifecycleTagPutReplacesRatherThanMergesTheRuleSet.cs` |
| `s3.s3-lifecycle-tag-retagging-an-object-moves-it-into-and-out-of-the-rule` | `5861b92` | ported | `S3/S3LifecycleTagRetaggingAnObjectMovesItIntoAndOutOfTheRule.cs` |
| `s3.s3-lifecycle-tag-rule-with-a-tag-filter-and-no-action-rejected` | `5861b92` | ported | `S3/S3LifecycleTagRuleWithATagFilterAndNoActionRejected.cs` |
| `s3.s3-lifecycle-tag-single-tag-filter-round-trips-as-filter-tag` | `5861b92` | ported | `S3/S3LifecycleTagSingleTagFilterRoundTripsAsFilterTag.cs` |
| `s3.s3-lifecycle-tag-tag-filter-key-over-128-characters-rejected` | `5861b92` | ported | `S3/S3LifecycleTagTagFilterKeyOver128CharactersRejected.cs` |
| `s3.s3-lifecycle-tag-tag-value-over-256-characters-rejected` | `5861b92` | ported | `S3/S3LifecycleTagTagValueOver256CharactersRejected.cs` |
| `s3.s3-lifecycle-tag-transition-default-minimum-object-size-rejects-an-undefined-value` | `5861b92` | ported | `S3/S3LifecycleTagTransitionDefaultMinimumObjectSizeRejectsAnUndefinedValue.cs` |
| `s3.s3-lifecycle-two-size-bounds-outside-and-rejected` | `5861b92` | ported | `S3/S3LifecycleTwoSizeBoundsOutsideAndRejected.cs` |
| `s3.s3-list-buckets-continuation-skips-a-bucket-deleted-mid-walk` | `5861b92` | ported | `S3/S3ListBucketsContinuationSkipsABucketDeletedMidWalk.cs` |
| `s3.s3-list-objects-v1-and-v2-agree-on-key-size-etag` | `5861b92` | ported | `S3/S3ListObjectsV1AndV2AgreeOnKeySizeEtag.cs` |
| `s3.s3-list-objects-v2-absent-bucket-rejected-no-such-bucket` | `5861b92` | ported | `S3/S3ListObjectsV2AbsentBucketRejectedNoSuchBucket.cs` |
| `s3.s3-list-objects-v2-malformed-continuation-token-rejected` | `5861b92` | ported | `S3/S3ListObjectsV2MalformedContinuationTokenRejected.cs` |
| `s3.s3-list-objects-v2-max-keys-one-pages-through-every-key` | `5861b92` | ported | `S3/S3ListObjectsV2MaxKeysOnePagesThroughEveryKey.cs` |
| `s3.s3-logging-partitioned-and-simple-prefix-together-rejected` | `5861b92` | ported | `S3/S3LoggingPartitionedAndSimplePrefixTogetherRejected.cs` |
| `s3.s3-metadata-annotation-table-enabled-by-update-defaults-to-sse-s3` | `5861b92` | not ported | S3 Tables |
| `s3.s3-metadata-journal-record-expiration-days-below-seven-rejected` | `5861b92` | ported | `S3/S3MetadataJournalRecordExpirationDaysBelowSevenRejected.cs` |
| `s3.s3-metrics-cfg-access-point-arn-filter-round-trips-alone-and-under-and` | `5861b92` | not ported | S3 Control access points |
| `s3.s3-metrics-cfg-and-requires-two-predicates-and-rejects-a-lone-tag` | `5861b92` | ported | `S3/S3MetricsCfgAndRequiresTwoPredicatesAndRejectsALoneTag.cs` |
| `s3.s3-metrics-cfg-colliding-ids-across-buckets-stay-bucket-scoped-through-delete` | `5861b92` | ported | `S3/S3MetricsCfgCollidingIdsAcrossBucketsStayBucketScopedThroughDelete.cs` |
| `s3.s3-metrics-cfg-e2e-tag-filter-buckets-lifecycle` | `5861b92` | not ported | CloudFormation stacks |
| `s3.s3-metrics-cfg-get-per-id-matches-the-list-entry` | `5861b92` | ported | `S3/S3MetricsCfgGetPerIdMatchesTheListEntry.cs` |
| `s3.s3-metrics-cfg-get-rejected-for-an-unknown-configuration-id` | `5861b92` | ported | `S3/S3MetricsCfgGetRejectedForAnUnknownConfigurationId.cs` |
| `s3.s3-metrics-cfg-list-key-reverts-to-omitted-after-last-delete` | `5861b92` | ported | `S3/S3MetricsCfgListKeyRevertsToOmittedAfterLastDelete.cs` |
| `s3.s3-metrics-cfg-list-truncates-at-one-hundred-and-the-token-returns-the-rest` | `5861b92` | ported | `S3/S3MetricsCfgListTruncatesAtOneHundredAndTheTokenReturnsTheRest.cs` |
| `s3.s3-metrics-cfg-new-id-rejected-at-one-thousand-until-one-is-deleted` | `5861b92` | ported | `S3/S3MetricsCfgNewIdRejectedAtOneThousandUntilOneIsDeleted.cs` |
| `s3.s3-metrics-cfg-prefix-only-filter-carries-no-tag-and-no-and` | `5861b92` | ported | `S3/S3MetricsCfgPrefixOnlyFilterCarriesNoTagAndNoAnd.cs` |
| `s3.s3-metrics-cfg-put-rejected-for-a-filter-carrying-both-tag-and-and` | `5861b92` | ported | `S3/S3MetricsCfgPutRejectedForAFilterCarryingBothTagAndAnd.cs` |
| `s3.s3-metrics-cfg-put-rejected-for-an-empty-filter` | `5861b92` | ported | `S3/S3MetricsCfgPutRejectedForAnEmptyFilter.cs` |
| `s3.s3-metrics-cfg-put-rejected-when-the-document-id-differs-from-the-parameter` | `5861b92` | ported | `S3/S3MetricsCfgPutRejectedWhenTheDocumentIdDiffersFromTheParameter.cs` |
| `s3.s3-metrics-cfg-put-replaces-rather-than-merges-the-configuration` | `5861b92` | ported | `S3/S3MetricsCfgPutReplacesRatherThanMergesTheConfiguration.cs` |
| `s3.s3-metrics-cfg-single-tag-round-trips-as-filter-tag-not-as-and-tags` | `5861b92` | ported | `S3/S3MetricsCfgSingleTagRoundTripsAsFilterTagNotAsAndTags.cs` |
| `s3.s3-metrics-cfg-tag-filter-matches-object-tags-written-at-put-and-afterwards` | `5861b92` | ported | `S3/S3MetricsCfgTagFilterMatchesObjectTagsWrittenAtPutAndAfterwards.cs` |
| `s3.s3-metrics-cfg-tag-filter-value-may-be-the-empty-string` | `5861b92` | ported | `S3/S3MetricsCfgTagFilterValueMayBeTheEmptyString.cs` |
| `s3.s3-multipart-object-copied-by-copy-object-lists-the-plain-md5-etag` | `5861b92` | ported | `S3/S3MultipartObjectCopiedByCopyObjectListsThePlainMd5Etag.cs` |
| `s3.s3-oac-grant-with-an-unknown-s3-action-rejected-malformed-policy` | `5861b92` | ported | `S3/S3OacGrantWithAnUnknownS3ActionRejectedMalformedPolicy.cs` |
| `s3.s3-object-lock-compliance-cannot-be-bypassed-while-governance-can` | `4df2823` | ported | `S3/S3ObjectLockComplianceCannotBeBypassedWhileGovernanceCan.cs` |
| `s3.s3-object-lock-default-retention-with-days-and-years-rejected-and-the-event-hold-default-kept` | `5861b92` | ported | `S3/S3ObjectLockDefaultRetentionWithDaysAndYearsRejectedAndTheEventHoldDefaultKept.cs` |
| `s3.s3-object-tag-set-returns-to-its-upload-tags-once-the-added-keys-are-removed` | `5861b92` | ported | `S3/S3ObjectTagSetReturnsToItsUploadTagsOnceTheAddedKeysAreRemoved.cs` |
| `s3.s3-objver-cli-jmespath-latest-filter-matches-the-sdk-derivation` | `5861b92` | ported | `S3/S3ObjverCliJmespathLatestFilterMatchesTheSdkDerivation.cs` |
| `s3.s3-objver-delete-marker-drops-the-key-from-the-latest-version-set` | `5861b92` | ported | `S3/S3ObjverDeleteMarkerDropsTheKeyFromTheLatestVersionSet.cs` |
| `s3.s3-objver-deleting-the-current-version-promotes-the-prior-version` | `5861b92` | ported | `S3/S3ObjverDeletingTheCurrentVersionPromotesThePriorVersion.cs` |
| `s3.s3-objver-disabling-versioning-rejected-malformed-xml` | `5861b92` | ported | `S3/S3ObjverDisablingVersioningRejectedMalformedXml.cs` |
| `s3.s3-objver-get-by-version-id-returns-the-noncurrent-bytes` | `5861b92` | ported | `S3/S3ObjverGetByVersionIdReturnsTheNoncurrentBytes.cs` |
| `s3.s3-objver-get-object-attributes-on-a-delete-marker-rejected` | `5861b92` | ported | `S3/S3ObjverGetObjectAttributesOnADeleteMarkerRejected.cs` |
| `s3.s3-objver-get-object-attributes-reports-size-and-unquoted-etag` | `5861b92` | ported | `S3/S3ObjverGetObjectAttributesReportsSizeAndUnquotedEtag.cs` |
| `s3.s3-objver-get-of-a-delete-marker-version-rejected-method-not-allowed` | `5861b92` | ported | `S3/S3ObjverGetOfADeleteMarkerVersionRejectedMethodNotAllowed.cs` |
| `s3.s3-objver-get-of-a-key-behind-a-delete-marker-rejected-nosuchkey` | `5861b92` | ported | `S3/S3ObjverGetOfAKeyBehindADeleteMarkerRejectedNosuchkey.cs` |
| `s3.s3-objver-get-with-a-malformed-version-id-rejected-invalid-argument` | `5861b92` | ported | `S3/S3ObjverGetWithAMalformedVersionIdRejectedInvalidArgument.cs` |
| `s3.s3-objver-get-with-another-keys-version-id-rejected-nosuchversion` | `5861b92` | ported | `S3/S3ObjverGetWithAnotherKeysVersionIdRejectedNosuchversion.cs` |
| `s3.s3-objver-head-object-agrees-with-the-version-listing` | `5861b92` | ported | `S3/S3ObjverHeadObjectAgreesWithTheVersionListing.cs` |
| `s3.s3-objver-head-of-a-delete-marker-version-rejected-405` | `5861b92` | ported | `S3/S3ObjverHeadOfADeleteMarkerVersionRejected405.cs` |
| `s3.s3-objver-latest-versions-name-the-most-recent-object-and-prod-data-facts` | `5861b92` | ported | `S3/S3ObjverLatestVersionsNameTheMostRecentObjectAndProdDataFacts.cs` |
| `s3.s3-objver-list-objects-v2-agrees-with-latest-versions-and-omits-owner` | `5861b92` | ported | `S3/S3ObjverListObjectsV2AgreesWithLatestVersionsAndOmitsOwner.cs` |
| `s3.s3-objver-list-versions-of-an-absent-bucket-rejected-nosuchbucket` | `5861b92` | ported | `S3/S3ObjverListVersionsOfAnAbsentBucketRejectedNosuchbucket.cs` |
| `s3.s3-objver-object-metadata-is-per-version` | `5861b92` | ported | `S3/S3ObjverObjectMetadataIsPerVersion.cs` |
| `s3.s3-objver-overwrite-keeps-one-latest-per-key-newest-first` | `5861b92` | ported | `S3/S3ObjverOverwriteKeepsOneLatestPerKeyNewestFirst.cs` |
| `s3.s3-objver-paginated-version-listing-follows-key-and-version-markers` | `5861b92` | ported | `S3/S3ObjverPaginatedVersionListingFollowsKeyAndVersionMarkers.cs` |
| `s3.s3-objver-pre-versioning-object-lists-as-the-null-version` | `5861b92` | ported | `S3/S3ObjverPreVersioningObjectListsAsTheNullVersion.cs` |
| `s3.s3-objver-prefix-listing-is-not-an-exact-key-match` | `5861b92` | ported | `S3/S3ObjverPrefixListingIsNotAnExactKeyMatch.cs` |
| `s3.s3-objver-version-id-marker-without-key-marker-rejected` | `5861b92` | ported | `S3/S3ObjverVersionIdMarkerWithoutKeyMarkerRejected.cs` |
| `s3.s3-objver-versioned-hardened-bucket-config-round-trips` | `5861b92` | ported | `S3/S3ObjverVersionedHardenedBucketConfigRoundTrips.cs` |
| `s3.s3-oc-create-bucket-enforced-accepts-an-owner-full-control-grant` | `5861b92` | ported | `S3/S3OcCreateBucketEnforcedAcceptsAnOwnerFullControlGrant.cs` |
| `s3.s3-oc-create-bucket-enforced-with-a-log-delivery-acl-rejected` | `5861b92` | ported | `S3/S3OcCreateBucketEnforcedWithALogDeliveryAclRejected.cs` |
| `s3.s3-oc-create-bucket-object-ownership-header-round-trips-each-value` | `5861b92` | ported | `S3/S3OcCreateBucketObjectOwnershipHeaderRoundTripsEachValue.cs` |
| `s3.s3-oc-create-bucket-object-writer-public-read-rejected-by-block-public-access` | `5861b92` | ported | `S3/S3OcCreateBucketObjectWriterPublicReadRejectedByBlockPublicAccess.cs` |
| `s3.s3-oc-create-bucket-public-read-acl-rejected-under-default-ownership` | `5861b92` | ported | `S3/S3OcCreateBucketPublicReadAclRejectedUnderDefaultOwnership.cs` |
| `s3.s3-oc-create-bucket-unknown-object-ownership-rejected-invalid-argument` | `5861b92` | ported | `S3/S3OcCreateBucketUnknownObjectOwnershipRejectedInvalidArgument.cs` |
| `s3.s3-oc-default-bucket-as-log-target-rejects-target-grants` | `5861b92` | ported | `S3/S3OcDefaultBucketAsLogTargetRejectsTargetGrants.cs` |
| `s3.s3-oc-delete-is-idempotent-and-scoped-to-its-bucket` | `5861b92` | ported | `S3/S3OcDeleteIsIdempotentAndScopedToItsBucket.cs` |
| `s3.s3-oc-deleted-controls-re-enable-bucket-acls` | `5861b92` | ported | `S3/S3OcDeletedControlsReEnableBucketAcls.cs` |
| `s3.s3-oc-deleted-controls-re-enable-object-acls` | `5861b92` | ported | `S3/S3OcDeletedControlsReEnableObjectAcls.cs` |
| `s3.s3-oc-derivation-groups-the-task-buckets-by-object-ownership` | `5861b92` | ported | `S3/S3OcDerivationGroupsTheTaskBucketsByObjectOwnership.cs` |
| `s3.s3-oc-e2e-get-bucket-ownership-controls-lifecycle` | `5861b92` | not ported | CloudFormation stacks |
| `s3.s3-oc-enforced-accepts-owner-only-canned-acls-on-put-object` | `5861b92` | ported | `S3/S3OcEnforcedAcceptsOwnerOnlyCannedAclsOnPutObject.cs` |
| `s3.s3-oc-enforced-copy-and-multipart-accept-an-owner-only-canned-acl` | `5861b92` | ported | `S3/S3OcEnforcedCopyAndMultipartAcceptAnOwnerOnlyCannedAcl.cs` |
| `s3.s3-oc-enforced-put-bucket-acl-rejected-even-for-the-private-canned-acl` | `5861b92` | ported | `S3/S3OcEnforcedPutBucketAclRejectedEvenForThePrivateCannedAcl.cs` |
| `s3.s3-oc-enforced-put-object-acl-rejected-even-for-the-private-canned-acl` | `5861b92` | ported | `S3/S3OcEnforcedPutObjectAclRejectedEvenForThePrivateCannedAcl.cs` |
| `s3.s3-oc-enforced-put-object-with-a-grant-header-rejected` | `5861b92` | ported | `S3/S3OcEnforcedPutObjectWithAGrantHeaderRejected.cs` |
| `s3.s3-oc-enforcing-hides-object-acl-grants-and-reverting-restores-them` | `5861b92` | ported | `S3/S3OcEnforcingHidesObjectAclGrantsAndRevertingRestoresThem.cs` |
| `s3.s3-oc-get-on-a-missing-bucket-is-not-shortcircuited-by-a-foreign-expected-bucket-owner` | `5861b92` | ported | `S3/S3OcGetOnAMissingBucketIsNotShortcircuitedByAForeignExpectedBucketOwner.cs` |
| `s3.s3-oc-object-writer-grant-header-replaces-the-owner-grant` | `5861b92` | ported | `S3/S3OcObjectWriterGrantHeaderReplacesTheOwnerGrant.cs` |
| `s3.s3-oc-ownership-controls-on-a-missing-bucket-rejected-no-such-bucket` | `5861b92` | ported | `S3/S3OcOwnershipControlsOnAMissingBucketRejectedNoSuchBucket.cs` |
| `s3.s3-oc-preferred-bucket-accepts-bucket-and-object-acls` | `5861b92` | ported | `S3/S3OcPreferredBucketAcceptsBucketAndObjectAcls.cs` |
| `s3.s3-oc-preferred-bucket-policy-requiring-bucket-owner-full-control-denies-puts-without-it` | `5861b92` | ported | `S3/S3OcPreferredBucketPolicyRequiringBucketOwnerFullControlDeniesPutsWithoutIt.cs` |
| `s3.s3-oc-put-replaces-the-single-rule-across-every-value` | `5861b92` | ported | `S3/S3OcPutReplacesTheSingleRuleAcrossEveryValue.cs` |
| `s3.s3-oc-put-two-rules-rejected-malformed-xml` | `5861b92` | ported | `S3/S3OcPutTwoRulesRejectedMalformedXml.cs` |
| `s3.s3-oc-put-unknown-object-ownership-rejected-malformed-xml` | `5861b92` | ported | `S3/S3OcPutUnknownObjectOwnershipRejectedMalformedXml.cs` |
| `s3.s3-oc-put-with-a-foreign-expected-bucket-owner-denied-and-leaves-the-rule` | `5861b92` | ported | `S3/S3OcPutWithAForeignExpectedBucketOwnerDeniedAndLeavesTheRule.cs` |
| `s3.s3-oc-put-zero-rules-rejected-malformed-xml` | `5861b92` | ported | `S3/S3OcPutZeroRulesRejectedMalformedXml.cs` |
| `s3.s3-oc-switch-to-enforced-rejected-while-the-bucket-acl-grants-log-delivery` | `5861b92` | ported | `S3/S3OcSwitchToEnforcedRejectedWhileTheBucketAclGrantsLogDelivery.cs` |
| `s3.s3-old-buckets-bucket-arn-is-derived-from-the-name` | `5861b92` | ported | `S3/S3OldBucketsBucketArnIsDerivedFromTheName.cs` |
| `s3.s3-old-buckets-bucket-region-filter-applies-before-the-max-buckets-page-cut` | `5861b92` | ported | `S3/S3OldBucketsBucketRegionFilterAppliesBeforeTheMaxBucketsPageCut.cs` |
| `s3.s3-old-buckets-bucket-region-filter-on-a-foreign-endpoint-rejected` | `5861b92` | ported | `S3/S3OldBucketsBucketRegionFilterOnAForeignEndpointRejected.cs` |
| `s3.s3-old-buckets-bucket-region-filter-selects-the-home-region` | `5861b92` | ported | `S3/S3OldBucketsBucketRegionFilterSelectsTheHomeRegion.cs` |
| `s3.s3-old-buckets-cli-jmespath-date-filter-agrees-with-the-sdk-count` | `5861b92` | ported | `S3/S3OldBucketsCliJmespathDateFilterAgreesWithTheSdkCount.cs` |
| `s3.s3-old-buckets-create-without-location-constraint-on-a-regional-endpoint-rejected` | `5861b92` | ported | `S3/S3OldBucketsCreateWithoutLocationConstraintOnARegionalEndpointRejected.cs` |
| `s3.s3-old-buckets-e2e-count-old-buckets-lifecycle` | `5861b92` | not ported | CloudFormation stacks |
| `s3.s3-old-buckets-fresh-creation-date-lands-inside-the-create-window` | `5861b92` | ported | `S3/S3OldBucketsFreshCreationDateLandsInsideTheCreateWindow.cs` |
| `s3.s3-old-buckets-head-bucket-with-a-foreign-expected-owner-rejected` | `5861b92` | ported | `S3/S3OldBucketsHeadBucketWithAForeignExpectedOwnerRejected.cs` |
| `s3.s3-old-buckets-list-buckets-malformed-continuation-token-rejected` | `5861b92` | ported | `S3/S3OldBucketsListBucketsMalformedContinuationTokenRejected.cs` |
| `s3.s3-old-buckets-list-buckets-max-buckets-above-ten-thousand-rejected` | `5861b92` | ported | `S3/S3OldBucketsListBucketsMaxBucketsAboveTenThousandRejected.cs` |
| `s3.s3-old-buckets-list-buckets-max-buckets-zero-rejected` | `5861b92` | ported | `S3/S3OldBucketsListBucketsMaxBucketsZeroRejected.cs` |
| `s3.s3-old-buckets-list-buckets-unknown-bucket-region-rejected` | `5861b92` | ported | `S3/S3OldBucketsListBucketsUnknownBucketRegionRejected.cs` |
| `s3.s3-old-buckets-listing-orders-by-name-not-by-creation-date` | `5861b92` | ported | `S3/S3OldBucketsListingOrdersByNameNotByCreationDate.cs` |
| `s3.s3-old-buckets-object-writes-do-not-move-creation-date` | `5861b92` | ported | `S3/S3OldBucketsObjectWritesDoNotMoveCreationDate.cs` |
| `s3.s3-old-buckets-prefix-filter-echoes-prefix-and-narrows-the-listing` | `5861b92` | ported | `S3/S3OldBucketsPrefixFilterEchoesPrefixAndNarrowsTheListing.cs` |
| `s3.s3-old-buckets-recreated-bucket-lists-a-later-creation-date` | `5861b92` | ported | `S3/S3OldBucketsRecreatedBucketListsALaterCreationDate.cs` |
| `s3.s3-old-buckets-regional-recreate-of-an-owned-bucket-rejected` | `5861b92` | ported | `S3/S3OldBucketsRegionalRecreateOfAnOwnedBucketRejected.cs` |
| `s3.s3-old-buckets-regional-view-advances-creation-date-on-a-config-write` | `5861b92` | ported | `S3/S3OldBucketsRegionalViewAdvancesCreationDateOnAConfigWrite.cs` |
| `s3.s3-old-buckets-unfiltered-listing-omits-bucket-region` | `5861b92` | ported | `S3/S3OldBucketsUnfilteredListingOmitsBucketRegion.cs` |
| `s3.s3-old-buckets-us-east-1-location-is-null-while-listing-names-the-region` | `5861b92` | ported | `S3/S3OldBucketsUsEast1LocationIsNullWhileListingNamesTheRegion.cs` |
| `s3.s3-old-buckets-us-east-1-recreate-of-an-owned-bucket-succeeds-without-duplicating` | `5861b92` | ported | `S3/S3OldBucketsUsEast1RecreateOfAnOwnedBucketSucceedsWithoutDuplicating.cs` |
| `s3.s3-old-buckets-us-east-1-view-keeps-creation-date-across-config-writes` | `5861b92` | ported | `S3/S3OldBucketsUsEast1ViewKeepsCreationDateAcrossConfigWrites.cs` |
| `s3.s3-pab-audit-walk-names-exactly-the-one-partial-bucket` | `5861b92` | ported | `S3/S3PabAuditWalkNamesExactlyTheOnePartialBucket.cs` |
| `s3.s3-pab-block-public-acls-rejects-a-public-read-bucket-acl` | `5861b92` | ported | `S3/S3PabBlockPublicAclsRejectsAPublicReadBucketAcl.cs` |
| `s3.s3-pab-block-public-acls-rejects-public-read-put-object-on-an-acl-enabled-bucket` | `5861b92` | ported | `S3/S3PabBlockPublicAclsRejectsPublicReadPutObjectOnAnAclEnabledBucket.cs` |
| `s3.s3-pab-block-public-policy-rejects-a-public-policy-under-the-upstream-shape` | `5861b92` | ported | `S3/S3PabBlockPublicPolicyRejectsAPublicPolicyUnderTheUpstreamShape.cs` |
| `s3.s3-pab-block-public-policy-rejects-a-re-put-of-the-policy-it-let-stand` | `5861b92` | ported | `S3/S3PabBlockPublicPolicyRejectsARePutOfThePolicyItLetStand.cs` |
| `s3.s3-pab-cli-text-query-prints-the-four-flags-in-member-order` | `5861b92` | ported | `S3/S3PabCliTextQueryPrintsTheFourFlagsInMemberOrder.cs` |
| `s3.s3-pab-e2e-check-buckets-public-access-lifecycle` | `5861b92` | not ported | CloudFormation stacks |
| `s3.s3-pab-empty-configuration-put-rejected-invalid-request` | `5861b92` | ported | `S3/S3PabEmptyConfigurationPutRejectedInvalidRequest.cs` |
| `s3.s3-pab-get-after-delete-rejected-no-such-configuration` | `5861b92` | ported | `S3/S3PabGetAfterDeleteRejectedNoSuchConfiguration.cs` |
| `s3.s3-pab-get-put-and-delete-on-a-missing-bucket-rejected-no-such-bucket` | `5861b92` | ported | `S3/S3PabGetPutAndDeleteOnAMissingBucketRejectedNoSuchBucket.cs` |
| `s3.s3-pab-ignore-public-acls-denies-anonymous-get-of-a-public-read-object` | `5861b92` | ported | `S3/S3PabIgnorePublicAclsDeniesAnonymousGetOfAPublicReadObject.cs` |
| `s3.s3-pab-ignore-public-acls-denies-anonymous-list-of-a-public-read-bucket` | `5861b92` | ported | `S3/S3PabIgnorePublicAclsDeniesAnonymousListOfAPublicReadBucket.cs` |
| `s3.s3-pab-ignore-public-acls-hides-the-stored-allusers-grant-from-acl-reads` | `5861b92` | ported | `S3/S3PabIgnorePublicAclsHidesTheStoredAllusersGrantFromAclReads.cs` |
| `s3.s3-pab-list-buckets-prefix-and-max-buckets-page-the-audit-walk` | `5861b92` | ported | `S3/S3PabListBucketsPrefixAndMaxBucketsPageTheAuditWalk.cs` |
| `s3.s3-pab-new-bucket-reads-back-all-four-blocks-on` | `5861b92` | ported | `S3/S3PabNewBucketReadsBackAllFourBlocksOn.cs` |
| `s3.s3-pab-object-ownership-enforced-outranks-block-public-acls-on-put-object` | `5861b92` | ported | `S3/S3PabObjectOwnershipEnforcedOutranksBlockPublicAclsOnPutObject.cs` |
| `s3.s3-pab-policy-status-without-a-policy-rejected-no-such-bucket-policy` | `5861b92` | ported | `S3/S3PabPolicyStatusWithoutAPolicyRejectedNoSuchBucketPolicy.cs` |
| `s3.s3-pab-restrict-public-buckets-denies-anonymous-get-through-a-public-policy` | `5861b92` | ported | `S3/S3PabRestrictPublicBucketsDeniesAnonymousGetThroughAPublicPolicy.cs` |
| `s3.s3-pab-three-member-put-reads-back-the-omitted-member-false` | `5861b92` | ported | `S3/S3PabThreeMemberPutReadsBackTheOmittedMemberFalse.cs` |
| `s3.s3-policy-status-public-only-when-the-source-vpc-condition-is-a-wildcard` | `5861b92` | ported | `S3/S3PolicyStatusPublicOnlyWhenTheSourceVpcConditionIsAWildcard.cs` |
| `s3.s3-prefix-scoped-deny-refuses-a-tenant-reseed-and-adds-no-version` | `5861b92` | ported | `S3/S3PrefixScopedDenyRefusesATenantReseedAndAddsNoVersion.cs` |
| `s3.s3-public-read-object-acl-rejected-when-block-public-acls-enabled` | `5861b92` | ported | `S3/S3PublicReadObjectAclRejectedWhenBlockPublicAclsEnabled.cs` |
| `s3.s3-put-object-checksum-mismatch-rejected-bad-digest` | `5861b92` | ported | `S3/S3PutObjectChecksumMismatchRejectedBadDigest.cs` |
| `s3.s3-put-object-with-a-deliberately-wrong-crc32-is-rejected-and-the-key-is-absent` | `4df2823` | ported | `S3/S3PutObjectWithADeliberatelyWrongCrc32IsRejectedAndTheKeyIsAbsent.cs` |
| `s3.s3-refused-conditional-gets-create-no-version-and-leave-the-object-intact` | `4df2823` | ported | `S3/S3RefusedConditionalGetsCreateNoVersionAndLeaveTheObjectIntact.cs` |
| `s3.s3-replication-rules-read-back-member-for-member-by-rule-id` | `5861b92` | ported | `S3/S3ReplicationRulesReadBackMemberForMemberByRuleId.cs` |
| `s3.s3-same-size-different-bytes-lists-distinct-etags` | `5861b92` | ported | `S3/S3SameSizeDifferentBytesListsDistinctEtags.cs` |
| `s3.s3-self-copy-changing-only-the-website-redirect-location-is-accepted` | `5861b92` | ported | `S3/S3SelfCopyChangingOnlyTheWebsiteRedirectLocationIsAccepted.cs` |
| `s3.s3-sha256-checksum-compares-content-across-buckets` | `5861b92` | ported | `S3/S3Sha256ChecksumComparesContentAcrossBuckets.cs` |
| `s3.s3-sse-kms-object-is-unreadable-while-its-cmk-is-disabled-and-readable-again-after` | `4df2823` | not ported | KMS keys |
| `s3.s3-ssec-and-endpoint-enforcement-secure-transport-deny-policy-refuses-plaintext-http-and-allows-https` | `4df2823` | known gap: SecureTransport | `S3/S3SsecAndEndpointEnforcementSecureTransportDenyPolicyRefusesPlaintextHttpAndAllowsHttps.cs` |
| `s3.s3-ssec-and-endpoint-enforcement-ssec-copy-to-sse-s3-without-the-copy-source-key-rejected` | `4df2823` | ported | `S3/S3SsecAndEndpointEnforcementSsecCopyToSseS3WithoutTheCopySourceKeyRejected.cs` |
| `s3.s3-ssec-and-endpoint-enforcement-ssec-multipart-upload-round-trips-only-with-the-customer-key` | `4df2823` | ported | `S3/S3SsecAndEndpointEnforcementSsecMultipartUploadRoundTripsOnlyWithTheCustomerKey.cs` |
| `s3.s3-ssec-and-endpoint-enforcement-ssec-request-over-plain-http-rejected` | `4df2823` | ported | `S3/S3SsecAndEndpointEnforcementSsecRequestOverPlainHttpRejected.cs` |
| `s3.s3-ssec-and-endpoint-enforcement-ssec-upload-part-copy-rekeys-an-ssec-source-into-a-multipart-object` | `4df2823` | ported | `S3/S3SsecAndEndpointEnforcementSsecUploadPartCopyRekeysAnSsecSourceIntoAMultipartObject.cs` |
| `s3.s3-ssec-and-endpoint-enforcement-website-endpoint-serving-an-ssec-object-rejected` | `4df2823` | ported | `S3/S3SsecAndEndpointEnforcementWebsiteEndpointServingAnSsecObjectRejected.cs` |
| `s3.s3-ssec-and-endpoint-enforcement-website-redirect-location-answers-301-while-rest-serves-the-body` | `4df2823` | ported | `S3/S3SsecAndEndpointEnforcementWebsiteRedirectLocationAnswers301WhileRestServesTheBody.cs` |
| `s3.s3-ssec-and-endpoint-enforcement-website-routing-rule-on-404-redirects-missing-keys` | `4df2823` | ported | `S3/S3SsecAndEndpointEnforcementWebsiteRoutingRuleOn404RedirectsMissingKeys.cs` |
| `s3.s3-strong-read-after-write` | `4df2823` | ported | `S3/S3StrongReadAfterWrite.cs` |
| `s3.s3-suspended-versioning-delete-replaces-the-null-version-with-a-null-delete-marker` | `5861b92` | ported | `S3/S3SuspendedVersioningDeleteReplacesTheNullVersionWithANullDeleteMarker.cs` |
| `s3.s3-tls-deny-policy-naming-another-buckets-arn-rejected-malformed-policy` | `5861b92` | ported | `S3/S3TlsDenyPolicyNamingAnotherBucketsArnRejectedMalformedPolicy.cs` |
| `s3.s3-two-bucket-compare-derives-differing-prefixes-identical-content` | `5861b92` | ported | `S3/S3TwoBucketCompareDerivesDifferingPrefixesIdenticalContent.cs` |
| `s3.s3-two-bucket-compare-surfaces-differing-structure-and-size` | `5861b92` | ported | `S3/S3TwoBucketCompareSurfacesDifferingStructureAndSize.cs` |
| `s3.s3-txtsim-bucket-location-null-only-for-us-east-1` | `5861b92` | ported | `S3/S3TxtsimBucketLocationNullOnlyForUsEast1.cs` |
| `s3.s3-txtsim-cli-cp-to-stdout-matches-sdk-get` | `5861b92` | ported | `S3/S3TxtsimCliCpToStdoutMatchesSdkGet.cs` |
| `s3.s3-txtsim-create-bucket-without-regional-constraint-rejected` | `5861b92` | ported | `S3/S3TxtsimCreateBucketWithoutRegionalConstraintRejected.cs` |
| `s3.s3-txtsim-e2e-most-similar-text-file-lifecycle` | `5861b92` | not ported | CloudFormation stacks |
| `s3.s3-txtsim-foreign-region-copy-excluded-by-bucket-location` | `5861b92` | ported | `S3/S3TxtsimForeignRegionCopyExcludedByBucketLocation.cs` |
| `s3.s3-txtsim-get-absent-text-key-rejected` | `5861b92` | ported | `S3/S3TxtsimGetAbsentTextKeyRejected.cs` |
| `s3.s3-txtsim-get-from-absent-bucket-rejected` | `5861b92` | ported | `S3/S3TxtsimGetFromAbsentBucketRejected.cs` |
| `s3.s3-txtsim-get-matching-if-none-match-rejected-not-modified` | `5861b92` | ported | `S3/S3TxtsimGetMatchingIfNoneMatchRejectedNotModified.cs` |
| `s3.s3-txtsim-get-stale-if-match-rejected-precondition-failed` | `5861b92` | ported | `S3/S3TxtsimGetStaleIfMatchRejectedPreconditionFailed.cs` |
| `s3.s3-txtsim-get-unknown-version-id-rejected` | `5861b92` | ported | `S3/S3TxtsimGetUnknownVersionIdRejected.cs` |
| `s3.s3-txtsim-head-bucket-names-the-true-home-region-from-either-endpoint` | `5861b92` | ported | `S3/S3TxtsimHeadBucketNamesTheTrueHomeRegionFromEitherEndpoint.cs` |
| `s3.s3-txtsim-list-buckets-max-buckets-pages-the-prefix` | `5861b92` | ported | `S3/S3TxtsimListBucketsMaxBucketsPagesThePrefix.cs` |
| `s3.s3-txtsim-list-objects-max-keys-pages-every-text-key` | `5861b92` | ported | `S3/S3TxtsimListObjectsMaxKeysPagesEveryTextKey.cs` |
| `s3.s3-txtsim-most-similar-text-file-derived-across-buckets` | `5861b92` | ported | `S3/S3TxtsimMostSimilarTextFileDerivedAcrossBuckets.cs` |
| `s3.s3-txtsim-overwritten-text-file-keeps-both-versions` | `5861b92` | ported | `S3/S3TxtsimOverwrittenTextFileKeepsBothVersions.cs` |
| `s3.s3-txtsim-range-beyond-text-length-rejected` | `5861b92` | ported | `S3/S3TxtsimRangeBeyondTextLengthRejected.cs` |
| `s3.s3-txtsim-ranged-get-returns-partial-text` | `5861b92` | ported | `S3/S3TxtsimRangedGetReturnsPartialText.cs` |
| `s3.s3-txtsim-reseeding-the-estate-leaves-the-answer-unchanged` | `5861b92` | ported | `S3/S3TxtsimReseedingTheEstateLeavesTheAnswerUnchanged.cs` |
| `s3.s3-txtsim-seeded-text-object-metadata-round-trips` | `5861b92` | ported | `S3/S3TxtsimSeededTextObjectMetadataRoundTrips.cs` |
| `s3.s3-versioned-bucket-with-noncurrent-versions-delete-rejected-not-empty` | `5861b92` | ported | `S3/S3VersionedBucketWithNoncurrentVersionsDeleteRejectedNotEmpty.cs` |
| `s3.s3-website-hosting-bare-folder-path-redirects-to-trailing-slash` | `f50b34c` | ported | `S3/S3WebsiteHostingBareFolderPathRedirectsToTrailingSlash.cs` |
| `s3.s3-website-hosting-cli-exit-status-separates-configured-from-unconfigured` | `5861b92` | ported | `S3/S3WebsiteHostingCliExitStatusSeparatesConfiguredFromUnconfigured.cs` |
| `s3.s3-website-hosting-config-coexists-with-block-public-access-and-stays-non-public` | `5861b92` | ported | `S3/S3WebsiteHostingConfigCoexistsWithBlockPublicAccessAndStaysNonPublic.cs` |
| `s3.s3-website-hosting-config-reads-identically-through-a-foreign-regional-client` | `5861b92` | ported | `S3/S3WebsiteHostingConfigReadsIdenticallyThroughAForeignRegionalClient.cs` |
| `s3.s3-website-hosting-delete-on-an-unconfigured-bucket-is-a-quiet-no-op` | `5861b92` | ported | `S3/S3WebsiteHostingDeleteOnAnUnconfiguredBucketIsAQuietNoOp.cs` |
| `s3.s3-website-hosting-derivation-selects-exactly-the-website-configured-buckets` | `5861b92` | ported | `S3/S3WebsiteHostingDerivationSelectsExactlyTheWebsiteConfiguredBuckets.cs` |
| `s3.s3-website-hosting-e2e-buckets-lifecycle` | `5861b92` | not ported | CloudFormation stacks |
| `s3.s3-website-hosting-error-document-round-trips-beside-the-index` | `5861b92` | ported | `S3/S3WebsiteHostingErrorDocumentRoundTripsBesideTheIndex.cs` |
| `s3.s3-website-hosting-get-rejected-for-a-bucket-never-configured` | `5861b92` | ported | `S3/S3WebsiteHostingGetRejectedForABucketNeverConfigured.cs` |
| `s3.s3-website-hosting-get-rejected-with-no-such-bucket-for-a-missing-bucket` | `5861b92` | ported | `S3/S3WebsiteHostingGetRejectedWithNoSuchBucketForAMissingBucket.cs` |
| `s3.s3-website-hosting-index-only-config-round-trips-with-every-other-member-absent` | `5861b92` | ported | `S3/S3WebsiteHostingIndexOnlyConfigRoundTripsWithEveryOtherMemberAbsent.cs` |
| `s3.s3-website-hosting-list-buckets-pages-through-every-candidate-one-at-a-time` | `5861b92` | ported | `S3/S3WebsiteHostingListBucketsPagesThroughEveryCandidateOneAtATime.cs` |
| `s3.s3-website-hosting-missing-key-with-no-error-document-is-rejected-with-the-default-error-page` | `f50b34c` | ported | `S3/S3WebsiteHostingMissingKeyWithNoErrorDocumentIsRejectedWithTheDefaultErrorPage.cs` |
| `s3.s3-website-hosting-put-rejected-for-a-non-redirect-http-code` | `5861b92` | ported | `S3/S3WebsiteHostingPutRejectedForANonRedirectHttpCode.cs` |
| `s3.s3-website-hosting-put-rejected-for-an-empty-configuration` | `5861b92` | ported | `S3/S3WebsiteHostingPutRejectedForAnEmptyConfiguration.cs` |
| `s3.s3-website-hosting-put-rejected-for-an-empty-index-suffix` | `5861b92` | ported | `S3/S3WebsiteHostingPutRejectedForAnEmptyIndexSuffix.cs` |
| `s3.s3-website-hosting-put-rejected-for-an-error-document-without-an-index` | `5861b92` | ported | `S3/S3WebsiteHostingPutRejectedForAnErrorDocumentWithoutAnIndex.cs` |
| `s3.s3-website-hosting-put-rejected-for-an-index-suffix-containing-a-slash` | `5861b92` | ported | `S3/S3WebsiteHostingPutRejectedForAnIndexSuffixContainingASlash.cs` |
| `s3.s3-website-hosting-put-rejected-for-an-unsupported-redirect-protocol` | `5861b92` | ported | `S3/S3WebsiteHostingPutRejectedForAnUnsupportedRedirectProtocol.cs` |
| `s3.s3-website-hosting-put-rejected-for-fifty-one-routing-rules` | `5861b92` | ported | `S3/S3WebsiteHostingPutRejectedForFiftyOneRoutingRules.cs` |
| `s3.s3-website-hosting-put-rejected-for-redirect-all-beside-an-index` | `5861b92` | ported | `S3/S3WebsiteHostingPutRejectedForRedirectAllBesideAnIndex.cs` |
| `s3.s3-website-hosting-put-rejected-for-replace-key-and-replace-key-prefix-together` | `5861b92` | ported | `S3/S3WebsiteHostingPutRejectedForReplaceKeyAndReplaceKeyPrefixTogether.cs` |
| `s3.s3-website-hosting-put-rejected-for-routing-rules-without-an-index` | `5861b92` | ported | `S3/S3WebsiteHostingPutRejectedForRoutingRulesWithoutAnIndex.cs` |
| `s3.s3-website-hosting-put-rejected-with-no-such-bucket-for-a-missing-bucket` | `5861b92` | ported | `S3/S3WebsiteHostingPutRejectedWithNoSuchBucketForAMissingBucket.cs` |
| `s3.s3-website-hosting-put-replaces-rather-than-merges-the-configuration` | `5861b92` | ported | `S3/S3WebsiteHostingPutReplacesRatherThanMergesTheConfiguration.cs` |
| `s3.s3-website-hosting-redirect-all-requests-round-trips-without-inventing-a-protocol` | `5861b92` | ported | `S3/S3WebsiteHostingRedirectAllRequestsRoundTripsWithoutInventingAProtocol.cs` |
| `s3.s3-website-hosting-redirect-all-requests-to-answers-301-to-the-target-host` | `f50b34c` | ported | `S3/S3WebsiteHostingRedirectAllRequestsToAnswers301ToTheTargetHost.cs` |
| `s3.s3-website-hosting-routing-rules-round-trip-in-order-with-nested-members` | `5861b92` | ported | `S3/S3WebsiteHostingRoutingRulesRoundTripInOrderWithNestedMembers.cs` |
| `s3.s3checksum-copy-object-computes-the-requested-algorithm-from-the-bytes` | `4df2823` | ported | `S3/S3checksumCopyObjectComputesTheRequestedAlgorithmFromTheBytes.cs` |
| `s3.s3checksum-crc32c-mismatch-rejected-and-no-object-lands` | `4df2823` | ported | `S3/S3checksumCrc32cMismatchRejectedAndNoObjectLands.cs` |
| `s3.s3checksum-digest-is-a-property-of-the-bytes-in-a-derived-second-region` | `4df2823` | ported | `S3/S3checksumDigestIsAPropertyOfTheBytesInADerivedSecondRegion.cs` |
| `s3.s3checksum-incompatible-algorithm-and-type-pairs-rejected` | `4df2823` | ported | `S3/S3checksumIncompatibleAlgorithmAndTypePairsRejected.cs` |
| `s3.s3checksum-malformed-header-rejected-as-invalid-request-not-baddigest` | `4df2823` | ported | `S3/S3checksumMalformedHeaderRejectedAsInvalidRequestNotBaddigest.cs` |
| `s3.s3checksum-part-scoped-read-returns-the-part-digest-not-the-composite` | `4df2823` | ported | `S3/S3checksumPartScopedReadReturnsThePartDigestNotTheComposite.cs` |
| `s3.s3checksum-presigned-put-query-crc32-mismatch-then-match` | `4df2823` | ported | `S3/S3checksumPresignedPutQueryCrc32MismatchThenMatch.cs` |
| `s3.s3checksum-presigned-put-query-malformed-base64-rejected` | `4df2823` | ported | `S3/S3checksumPresignedPutQueryMalformedBase64Rejected.cs` |
| `s3.s3checksum-presigned-put-query-sha256-mismatch-then-match` | `4df2823` | ported | `S3/S3checksumPresignedPutQuerySha256MismatchThenMatch.cs` |
| `s3.s3checksum-sha256-mismatch-refuses-the-overwrite-and-the-stored-bytes-survive` | `4df2823` | ported | `S3/S3checksumSha256MismatchRefusesTheOverwriteAndTheStoredBytesSurvive.cs` |
| `s3.s3checksum-upload-part-mismatch-rejected-and-the-part-is-absent` | `4df2823` | ported | `S3/S3checksumUploadPartMismatchRejectedAndThePartIsAbsent.cs` |
| `s3.s3crr-a-version-delete-is-never-replicated-even-with-marker-replication-enabled` | `4df2823` | ported | `S3/S3crrAVersionDeleteIsNeverReplicatedEvenWithMarkerReplicationEnabled.cs` |
| `s3.s3crr-a-write-to-the-replica-never-propagates-back-to-the-source` | `4df2823` | ported | `S3/S3crrAWriteToTheReplicaNeverPropagatesBackToTheSource.cs` |
| `s3.s3crr-delete-marker-replicates-only-where-marker-replication-is-enabled` | `4df2823` | ported | `S3/S3crrDeleteMarkerReplicatesOnlyWhereMarkerReplicationIsEnabled.cs` |
| `s3.s3crr-new-object-replicates-byte-identical-to-a-derived-peer-region` | `4df2823` | ported | `S3/S3crrNewObjectReplicatesByteIdenticalToADerivedPeerRegion.cs` |
| `s3.s3crr-object-written-before-the-rule-is-never-backfilled` | `4df2823` | ported | `S3/S3crrObjectWrittenBeforeTheRuleIsNeverBackfilled.cs` |
| `s3.s3crr-replication-fails-visibly-when-the-role-cannot-write-the-destination` | `4df2823` | ported | `S3/S3crrReplicationFailsVisiblyWhenTheRoleCannotWriteTheDestination.cs` |
| `s3.s3unicode-a-nul-byte-in-an-object-key-is-rejected` | `4df2823` | ported | `S3/S3unicodeANulByteInAnObjectKeyIsRejected.cs` |
| `s3.s3unicode-astral-emoji-key-and-opaque-body-are-byte-exact` | `4df2823` | ported | `S3/S3unicodeAstralEmojiKeyAndOpaqueBodyAreByteExact.cs` |
| `s3.s3unicode-carriage-return-in-a-key-survives-the-list-xml-byte-exact` | `4df2823` | ported | `S3/S3unicodeCarriageReturnInAKeySurvivesTheListXmlByteExact.cs` |
| `s3.s3unicode-combining-marks-in-a-key-are-not-normalised` | `4df2823` | ported | `S3/S3unicodeCombiningMarksInAKeyAreNotNormalised.cs` |
| `s3.s3unicode-copy-source-with-plus-and-percent-resolves-literally` | `4df2823` | ported | `S3/S3unicodeCopySourceWithPlusAndPercentResolvesLiterally.cs` |
| `s3.s3unicode-delete-objects-xml-rejects-a-control-char-a-put-key-accepts` | `4df2823` | ported | `S3/S3unicodeDeleteObjectsXmlRejectsAControlCharAPutKeyAccepts.cs` |
| `s3.s3unicode-leading-and-trailing-spaces-in-a-key-are-preserved` | `4df2823` | ported | `S3/S3unicodeLeadingAndTrailingSpacesInAKeyArePreserved.cs` |
| `s3.s3unicode-list-objects-url-encoding-is-form-encoded-not-rfc3986` | `4df2823` | ported | `S3/S3unicodeListObjectsUrlEncodingIsFormEncodedNotRfc3986.cs` |
| `s3.s3unicode-list-objects-with-an-unsupported-encoding-type-is-rejected` | `4df2823` | ported | `S3/S3unicodeListObjectsWithAnUnsupportedEncodingTypeIsRejected.cs` |
| `s3.s3unicode-object-tag-value-with-an-astral-emoji-rejected` | `4df2823` | ported | `S3/S3unicodeObjectTagValueWithAnAstralEmojiRejected.cs` |
| `s3.s3unicode-rfc3986-reserved-chars-in-a-key-are-literal` | `4df2823` | ported | `S3/S3unicodeRfc3986ReservedCharsInAKeyAreLiteral.cs` |
| `s3.s3x-s3express-session-and-listing-cross-bucket-token-denied` | `abd0811` | ported | `S3/S3xS3expressSessionAndListingCrossBucketTokenDenied.cs` |
| `s3.s3x-s3express-session-and-listing-expired-token-denied` | `abd0811` | ported | `S3/S3xS3expressSessionAndListingExpiredTokenDenied.cs` |
| `s3.s3x-s3express-session-and-listing-inflight-mpu-prefix-listed` | `abd0811` | ported | `S3/S3xS3expressSessionAndListingInflightMpuPrefixListed.cs` |
| `s3.s3x-s3express-session-and-listing-non-slash-delimiter-rejected` | `abd0811` | ported | `S3/S3xS3expressSessionAndListingNonSlashDelimiterRejected.cs` |
| `s3.s3x-s3express-session-and-listing-readonly-session-put-denied` | `abd0811` | ported | `S3/S3xS3expressSessionAndListingReadonlySessionPutDenied.cs` |
| `s3.s3x-s3express-session-and-listing-readwrite-session-round-trip` | `abd0811` | ported | `S3/S3xS3expressSessionAndListingReadwriteSessionRoundTrip.cs` |
| `s3.s3x-s3express-session-and-listing-start-after-rejected` | `abd0811` | ported | `S3/S3xS3expressSessionAndListingStartAfterRejected.cs` |
| `s3.s3x-s3express-session-and-listing-unterminated-prefix-rejected` | `abd0811` | ported | `S3/S3xS3expressSessionAndListingUnterminatedPrefixRejected.cs` |
| `s3.secure-transport-policy-plain-http-denied` | `4df2823` | known gap: SecureTransport | `S3/SecureTransportPolicyPlainHttpDenied.cs` |
| `s3.seeded-prefix-survives-clear-and-reseed-identically` | `5861b92` | ported | `S3/SeededPrefixSurvivesClearAndReseedIdentically.cs` |
| `s3.select-object-content-permission-denied` | `4df2823` | ported | `S3/SelectObjectContentPermissionDenied.cs` |
| `s3.self-copy-without-a-class-header-is-admitted-once-a-bucket-default-is-set` | `f50b34c` | ported | `S3/SelfCopyWithoutAClassHeaderIsAdmittedOnceABucketDefaultIsSet.cs` |
| `s3.server-access-log-key-format-naming-both-forms-rejected` | `5861b92` | ported | `S3/ServerAccessLogKeyFormatNamingBothFormsRejected.cs` |
| `s3.server-access-log-partition-date-source-outside-its-values-rejected` | `5861b92` | ported | `S3/ServerAccessLogPartitionDateSourceOutsideItsValuesRejected.cs` |
| `s3.server-access-log-partitioned-key-format-round-trips-through-each-form` | `5861b92` | ported | `S3/ServerAccessLogPartitionedKeyFormatRoundTripsThroughEachForm.cs` |
| `s3.server-access-log-target-on-directory-bucket-rejected` | `5861b92` | ported | `S3/ServerAccessLogTargetOnDirectoryBucketRejected.cs` |
| `s3.session-put-object-encryption-override-rejected` | `5861b92` | ported | `S3/SessionPutObjectEncryptionOverrideRejected.cs` |
| `s3.sha512-completion-with-a-composite-of-misordered-part-digests-rejected` | `8105249` | ported | `S3/Sha512CompletionWithACompositeOfMisorderedPartDigestsRejected.cs` |
| `s3.sha512-part-copy-upload-completion-without-a-part-digest-rejected` | `8105249` | ported | `S3/Sha512PartCopyUploadCompletionWithoutAPartDigestRejected.cs` |
| `s3.sha512-upload-built-by-part-copy-completes-to-the-composite-of-its-range-digests` | `8105249` | ported | `S3/Sha512UploadBuiltByPartCopyCompletesToTheCompositeOfItsRangeDigests.cs` |
| `s3.shared-prefix-rules-with-disjoint-suffixes-route-each-key-to-its-own-queue` | `5861b92` | ported | `S3/SharedPrefixRulesWithDisjointSuffixesRouteEachKeyToItsOwnQueue.cs` |
| `s3.signed-header-value-interior-tab-is-folded-for-signing-and-stored` | `5861b92` | ported | `S3/SignedHeaderValueInteriorTabIsFoldedForSigningAndStored.cs` |
| `s3.signed-iso-8859-1-header-bytes-are-signed-as-sent-and-stored` | `5861b92` | ported | `S3/SignedIso88591HeaderBytesAreSignedAsSentAndStored.cs` |
| `s3.sigv4skew-cross-region-credential-scope-rejected` | `4df2823` | ported | `S3/Sigv4skewCrossRegionCredentialScopeRejected.cs` |
| `s3.sigv4skew-future-dated-put-outside-window-rejected` | `4df2823` | ported | `S3/Sigv4skewFutureDatedPutOutsideWindowRejected.cs` |
| `s3.sigv4skew-past-dated-put-outside-window-rejected` | `4df2823` | ported | `S3/Sigv4skewPastDatedPutOutsideWindowRejected.cs` |
| `s3.sigv4skew-presigned-get-altered-expires-param-rejected` | `4df2823` | ported | `S3/Sigv4skewPresignedGetAlteredExpiresParamRejected.cs` |
| `s3.sigv4skew-presigned-get-date-shifted-one-second-rejected` | `4df2823` | ported | `S3/Sigv4skewPresignedGetDateShiftedOneSecondRejected.cs` |
| `s3.sigv4skew-presigned-get-refusal-names-its-expiry-window` | `4df2823` | ported | `S3/Sigv4skewPresignedGetRefusalNamesItsExpiryWindow.cs` |
| `s3.sigv4skew-presigned-put-after-expiry-writes-no-object-rejected` | `4df2823` | ported | `S3/Sigv4skewPresignedPutAfterExpiryWritesNoObjectRejected.cs` |
| `s3.sigv4skew-window-enforced-in-derived-second-region-rejected` | `4df2823` | ported | `S3/Sigv4skewWindowEnforcedInDerivedSecondRegionRejected.cs` |
| `s3.single-put-object-of-thirty-two-mib-round-trips-exactly` | `abd0811` | ported | `S3/SinglePutObjectOfThirtyTwoMibRoundTripsExactly.cs` |
| `s3.slash-only-object-keys-round-trip-in-path-style-without-touching-bucket` | `f50b34c` | ported | `S3/SlashOnlyObjectKeysRoundTripInPathStyleWithoutTouchingBucket.cs` |
| `s3.sse-c-checksum-multipart-complete-without-customer-key-rejected` | `5861b92` | ported | `S3/SseCChecksumMultipartCompleteWithoutCustomerKeyRejected.cs` |
| `s3.sse-c-multipart-upload-completes-without-customer-key-headers` | `5861b92` | ported | `S3/SseCMultipartUploadCompletesWithoutCustomerKeyHeaders.cs` |
| `s3.sse-c-wrong-customer-key-rejected` | `4df2823` | ported | `S3/SseCWrongCustomerKeyRejected.cs` |
| `s3.sse-kms` | `4df2823` | not ported | KMS keys |
| `s3.sse-kms-bucket-default-key-yields-to-a-key-named-on-put-object` | `f50b34c` | ported | `S3/SseKmsBucketDefaultKeyYieldsToAKeyNamedOnPutObject.cs` |
| `s3.sse-s3-default` | `4df2823` | ported | `S3/SseS3Default.cs` |
| `s3.sse-s3-explicit` | `4df2823` | ported | `S3/SseS3Explicit.cs` |
| `s3.ssec-algorithm-other-than-aes256-rejected-and-object-kept` | `5861b92` | ported | `S3/SsecAlgorithmOtherThanAes256RejectedAndObjectKept.cs` |
| `s3.ssec-head-object-requires-the-matching-customer-key` | `4df2823` | ported | `S3/SsecHeadObjectRequiresTheMatchingCustomerKey.cs` |
| `s3.sseinv-cli-text-query-renders-an-absent-kms-key-id-as-none` | `5861b92` | ported | `S3/SseinvCliTextQueryRendersAnAbsentKmsKeyIdAsNone.cs` |
| `s3.sseinv-default-encryption-with-zero-or-two-rules-rejected` | `5861b92` | ported | `S3/SseinvDefaultEncryptionWithZeroOrTwoRulesRejected.cs` |
| `s3.sseinv-get-bucket-encryption-on-a-missing-bucket-rejected` | `5861b92` | ported | `S3/SseinvGetBucketEncryptionOnAMissingBucketRejected.cs` |
| `s3.sseinv-kms-master-key-id-with-an-aes256-default-rejected` | `5861b92` | ported | `S3/SseinvKmsMasterKeyIdWithAnAes256DefaultRejected.cs` |
| `s3.sseinv-new-bucket-default-is-sse-s3-with-bucket-key-off-and-sse-c-blocked` | `5861b92` | ported | `S3/SseinvNewBucketDefaultIsSseS3WithBucketKeyOffAndSseCBlocked.cs` |
| `s3.sseinv-put-object-aes256-with-a-kms-key-id-rejected` | `5861b92` | ported | `S3/SseinvPutObjectAes256WithAKmsKeyIdRejected.cs` |
| `s3.sseinv-unknown-sse-algorithm-rejected` | `5861b92` | ported | `S3/SseinvUnknownSseAlgorithmRejected.cs` |
| `s3.ssl-deny-bucket-policy-plain-http-head-refusal-carries-no-body` | `5861b92` | known gap: SecureTransport | `S3/SslDenyBucketPolicyPlainHttpHeadRefusalCarriesNoBody.cs` |
| `s3.start-after-a-common-prefix-skips-the-whole-subdirectory` | `5861b92` | ported | `S3/StartAfterACommonPrefixSkipsTheWholeSubdirectory.cs` |
| `s3.storage-class-condition-denies-archive-class-writes-rejected` | `8105249` | ported | `S3/StorageClassConditionDeniesArchiveClassWritesRejected.cs` |
| `s3.storage-class-reduced-redundancy` | `4df2823` | ported | `S3/StorageClassReducedRedundancy.cs` |
| `s3.storage-class-standard` | `4df2823` | ported | `S3/StorageClassStandard.cs` |
| `s3.streaming-put-keeps-only-the-codings-after-aws-chunked` | `8105249` | ported | `S3/StreamingPutKeepsOnlyTheCodingsAfterAwsChunked.cs` |
| `s3.streaming-put-non-final-chunk-under-8192-bytes-rejected` | `8105249` | ported | `S3/StreamingPutNonFinalChunkUnder8192BytesRejected.cs` |
| `s3.streaming-put-short-chunk-outranks-a-wrong-decoded-length` | `8105249` | ported | `S3/StreamingPutShortChunkOutranksAWrongDecodedLength.cs` |
| `s3.streaming-put-without-aws-chunked-content-encoding` | `8105249` | ported | `S3/StreamingPutWithoutAwsChunkedContentEncoding.cs` |
| `s3.suffix-filters-sharing-only-a-final-character-coexist-and-route-apart` | `5861b92` | ported | `S3/SuffixFiltersSharingOnlyAFinalCharacterCoexistAndRouteApart.cs` |
| `s3.topic-notification-without-event-types-rejected` | `5861b92` | ported | `S3/TopicNotificationWithoutEventTypesRejected.cs` |
| `s3.undelimited-listing-is-flat-and-omits-common-prefixes` | `5861b92` | ported | `S3/UndelimitedListingIsFlatAndOmitsCommonPrefixes.cs` |
| `s3.unrestored-glacier-object-keeps-tags-and-attributes-live-while-its-bytes-are-withheld` | `f50b34c` | ported | `S3/UnrestoredGlacierObjectKeepsTagsAndAttributesLiveWhileItsBytesAreWithheld.cs` |
| `s3.unsigned-x-amz-headers-do-not-take-effect` | `5861b92` | ported | `S3/UnsignedXAmzHeadersDoNotTakeEffect.cs` |
| `s3.unversioned-delete-leaves-no-version-to-recover` | `5861b92` | ported | `S3/UnversionedDeleteLeavesNoVersionToRecover.cs` |
| `s3.unversioned-overwrite-and-delete-drop-the-object-annotations` | `5861b92` | ported | `S3/UnversionedOverwriteAndDeleteDropTheObjectAnnotations.cs` |
| `s3.update-object-encryption-alias-arn-rejected` | `5861b92` | not ported | KMS keys |
| `s3.update-object-encryption-applies-a-bucket-key-only-when-asked` | `5861b92` | not ported | KMS keys |
| `s3.update-object-encryption-behind-a-delete-marker-rejected` | `5861b92` | not ported | KMS keys |
| `s3.update-object-encryption-bucket-key-setting-follows-each-update` | `5861b92` | not ported | KMS keys |
| `s3.update-object-encryption-customer-key-source-object-rejected` | `5861b92` | not ported | KMS keys |
| `s3.update-object-encryption-deleted-version-rejected` | `abd0811` | not ported | KMS keys |
| `s3.update-object-encryption-dsse-kms-source-object-rejected` | `5861b92` | not ported | KMS keys |
| `s3.update-object-encryption-dual-layer-kms-source-object-rejected` | `5861b92` | not ported | KMS keys |
| `s3.update-object-encryption-error-paths` | `abd0811` | not ported | KMS keys |
| `s3.update-object-encryption-error-preconditions` | `abd0811` | not ported | KMS keys |
| `s3.update-object-encryption-errors` | `4df2823` | not ported | KMS keys |
| `s3.update-object-encryption-keeps-a-glacier-object-archived-and-its-metadata` | `5861b92` | not ported | KMS keys |
| `s3.update-object-encryption-key-arn-from-another-region-rejected` | `5861b92` | not ported | KMS keys |
| `s3.update-object-encryption-key-arn-in-another-partition-rejected` | `5861b92` | not ported | KMS keys |
| `s3.update-object-encryption-on-a-dsse-kms-object-rejected` | `5861b92` | not ported | KMS keys |
| `s3.update-object-encryption-on-an-sse-c-object-rejected` | `5861b92` | not ported | KMS keys |
| `s3.update-object-encryption-on-directory-bucket-object-rejected` | `f50b34c` | not ported | KMS keys |
| `s3.update-object-encryption-on-replicated-source-leaves-replica-unchanged` | `5861b92` | not ported | KMS keys |
| `s3.update-object-encryption-rekeys-every-general-purpose-storage-class-in-place` | `f50b34c` | not ported | KMS keys |
| `s3.update-object-encryption-rekeys-sse-kms-object-to-a-different-customer-managed-key` | `abd0811` | not ported | KMS keys |
| `s3.update-object-encryption-version-scoped-other-versions-untouched` | `abd0811` | not ported | KMS keys |
| `s3.update-object-encryption-without-an-encryption-method-rejected` | `5861b92` | not ported | KMS keys |
| `s3.upload-id-open-when-its-bucket-was-deleted-rejected-in-the-recreated-bucket` | `5861b92` | ported | `S3/UploadIdOpenWhenItsBucketWasDeletedRejectedInTheRecreatedBucket.cs` |
| `s3.upload-part-body-altered-after-signing-rejected-and-part-not-listed` | `5861b92` | ported | `S3/UploadPartBodyAlteredAfterSigningRejectedAndPartNotListed.cs` |
| `s3.upload-part-content-md5-on-directory-bucket-rejected` | `5861b92` | ported | `S3/UploadPartContentMd5OnDirectoryBucketRejected.cs` |
| `s3.upload-part-copy-absent-source-key-rejected` | `5861b92` | ported | `S3/UploadPartCopyAbsentSourceKeyRejected.cs` |
| `s3.upload-part-copy-foreign-expected-source-bucket-owner-rejected` | `5861b92` | ported | `S3/UploadPartCopyForeignExpectedSourceBucketOwnerRejected.cs` |
| `s3.upload-part-copy-foreign-expected-source-owner-rejected` | `5861b92` | ported | `S3/UploadPartCopyForeignExpectedSourceOwnerRejected.cs` |
| `s3.upload-part-copy-from-a-delete-marker-version-rejected` | `5861b92` | ported | `S3/UploadPartCopyFromADeleteMarkerVersionRejected.cs` |
| `s3.upload-part-copy-from-a-tagged-source-completes-with-an-empty-tag-set` | `f50b34c` | ported | `S3/UploadPartCopyFromATaggedSourceCompletesWithAnEmptyTagSet.cs` |
| `s3.upload-part-copy-from-an-unrestored-glacier-source-rejected` | `f50b34c` | ported | `S3/UploadPartCopyFromAnUnrestoredGlacierSourceRejected.cs` |
| `s3.upload-part-copy-if-none-match-false-beside-true-if-modified-since-rejected` | `5861b92` | ported | `S3/UploadPartCopyIfNoneMatchFalseBesideTrueIfModifiedSinceRejected.cs` |
| `s3.upload-part-copy-ignores-range-header-and-copies-whole-source` | `5861b92` | ported | `S3/UploadPartCopyIgnoresRangeHeaderAndCopiesWholeSource.cs` |
| `s3.upload-part-copy-into-a-crc32c-upload-records-each-copied-ranges-crc32c-in-the-object-parts` | `8105249` | ported | `S3/UploadPartCopyIntoACrc32cUploadRecordsEachCopiedRangesCrc32cInTheObjectParts.cs` |
| `s3.upload-part-copy-into-a-crc64nvme-full-object-upload-completes-to-the-copied-bytes-checksum` | `8105249` | ported | `S3/UploadPartCopyIntoACrc64nvmeFullObjectUploadCompletesToTheCopiedBytesChecksum.cs` |
| `s3.upload-part-copy-into-a-sha256-upload-stores-each-copied-ranges-digest` | `f50b34c` | ported | `S3/UploadPartCopyIntoASha256UploadStoresEachCopiedRangesDigest.cs` |
| `s3.upload-part-copy-into-an-xxhash64-upload-digests-only-the-copied-range` | `8105249` | ported | `S3/UploadPartCopyIntoAnXxhash64UploadDigestsOnlyTheCopiedRange.cs` |
| `s3.upload-part-copy-leaves-the-completed-object-without-source-annotations` | `5861b92` | ported | `S3/UploadPartCopyLeavesTheCompletedObjectWithoutSourceAnnotations.cs` |
| `s3.upload-part-copy-of-an-annotated-object-completes-without-its-annotations` | `5861b92` | ported | `S3/UploadPartCopyOfAnAnnotatedObjectCompletesWithoutItsAnnotations.cs` |
| `s3.upload-part-copy-part-number-over-ten-thousand-rejected` | `5861b92` | ported | `S3/UploadPartCopyPartNumberOverTenThousandRejected.cs` |
| `s3.upload-part-copy-range-etag-is-the-md5-of-the-copied-bytes-and-feeds-the-composite-etag` | `5861b92` | ported | `S3/UploadPartCopyRangeEtagIsTheMd5OfTheCopiedBytesAndFeedsTheCompositeEtag.cs` |
| `s3.upload-part-copy-range-one-past-source-end-rejected` | `5861b92` | ported | `S3/UploadPartCopyRangeOnePastSourceEndRejected.cs` |
| `s3.upload-part-copy-range-past-the-source-end-rejected` | `5861b92` | ported | `S3/UploadPartCopyRangePastTheSourceEndRejected.cs` |
| `s3.upload-part-copy-refuses-a-part-one-byte-over-5-gib-and-takes-one-at-5-gib` | `5861b92` | known gap: S3ObjectSize | `S3/UploadPartCopyRefusesAPartOneByteOver5GibAndTakesOneAt5Gib.cs` |
| `s3.upload-part-copy-source-if-match-takes-a-composite-etag-and-refuses-it-once-stale` | `4df2823` | ported | `S3/UploadPartCopySourceIfMatchTakesACompositeEtagAndRefusesItOnceStale.cs` |
| `s3.upload-part-copy-source-key-with-plus-space-and-multibyte-pins-etags` | `abd0811` | ported | `S3/UploadPartCopySourceKeyWithPlusSpaceAndMultibytePinsEtags.cs` |
| `s3.upload-part-copy-true-if-match-overrides-false-if-unmodified-since` | `5861b92` | ported | `S3/UploadPartCopyTrueIfMatchOverridesFalseIfUnmodifiedSince.cs` |
| `s3.upload-part-crc32c-parts-combine-into-the-full-object-crc32c` | `5861b92` | ported | `S3/UploadPartCrc32cPartsCombineIntoTheFullObjectCrc32c.cs` |
| `s3.upload-part-of-twenty-mib-completes-and-reads-back-exactly` | `4df2823` | ported | `S3/UploadPartOfTwentyMibCompletesAndReadsBackExactly.cs` |
| `s3.upload-part-sha1-checksums-compose-into-a-composite-object-checksum` | `5861b92` | ported | `S3/UploadPartSha1ChecksumsComposeIntoACompositeObjectChecksum.cs` |
| `s3.upload-part-with-a-malformed-content-md5-rejected` | `5861b92` | ported | `S3/UploadPartWithAMalformedContentMd5Rejected.cs` |
| `s3.upload-part-with-a-mismatched-xxhash128-rejected-and-no-part-is-stored` | `f50b34c` | ported | `S3/UploadPartWithAMismatchedXxhash128RejectedAndNoPartIsStored.cs` |
| `s3.upload-part-with-a-mismatched-xxhash3-rejected` | `5861b92` | ported | `S3/UploadPartWithAMismatchedXxhash3Rejected.cs` |
| `s3.upload-part-with-a-wrong-crc32-rejected-and-only-the-matching-part-listed` | `f50b34c` | ported | `S3/UploadPartWithAWrongCrc32RejectedAndOnlyTheMatchingPartListed.cs` |
| `s3.upload-part-with-a-wrong-xxhash64-is-rejected-and-the-right-one-is-stored` | `5861b92` | ported | `S3/UploadPartWithAWrongXxhash64IsRejectedAndTheRightOneIsStored.cs` |
| `s3.upload-part-wrong-crc64nvme-rejected-and-list-parts-reports-the-true-one` | `f50b34c` | ported | `S3/UploadPartWrongCrc64nvmeRejectedAndListPartsReportsTheTrueOne.cs` |
| `s3.upload-part-wrong-sha512-rejected-and-part-slot-stays-empty` | `5861b92` | ported | `S3/UploadPartWrongSha512RejectedAndPartSlotStaysEmpty.cs` |
| `s3.upload-part-xxhash128-part-digests-are-stored-and-compose-the-object-checksum` | `f50b34c` | ported | `S3/UploadPartXxhash128PartDigestsAreStoredAndComposeTheObjectChecksum.cs` |
| `s3.upload-part-xxhash3-part-checksums-compose-the-object-checksum` | `5861b92` | ported | `S3/UploadPartXxhash3PartChecksumsComposeTheObjectChecksum.cs` |
| `s3.version-delete-removes-annotations-delete-marker-keeps-them` | `5861b92` | ported | `S3/VersionDeleteRemovesAnnotationsDeleteMarkerKeepsThem.cs` |
| `s3.version-id-condition-denies-reads-of-one-version-rejected` | `8105249` | ported | `S3/VersionIdConditionDeniesReadsOfOneVersionRejected.cs` |
| `s3.versioned-bucket-delete-with-noncurrent-versions-rejected` | `5861b92` | ported | `S3/VersionedBucketDeleteWithNoncurrentVersionsRejected.cs` |
| `s3.versioned-delete-objects-noncurrent-etag-rejected-and-adds-no-delete-marker` | `f50b34c` | ported | `S3/VersionedDeleteObjectsNoncurrentEtagRejectedAndAddsNoDeleteMarker.cs` |
| `s3.versioned-multipart-uploads-of-one-key-current-version-is-the-later-initiated` | `8105249` | ported | `S3/VersionedMultipartUploadsOfOneKeyCurrentVersionIsTheLaterInitiated.cs` |
| `s3.versioned-sse-s3-bucket-configuration-round-trips` | `5861b92` | ported | `S3/VersionedSseS3BucketConfigurationRoundTrips.cs` |
| `s3.versioning-configuration-without-status-rejected-on-enabled-bucket` | `8105249` | ported | `S3/VersioningConfigurationWithoutStatusRejectedOnEnabledBucket.cs` |
| `s3.versioning-configuration-without-status-rejected-on-unversioned-bucket` | `8105249` | ported | `S3/VersioningConfigurationWithoutStatusRejectedOnUnversionedBucket.cs` |
| `s3.versioning-delete-marker` | `4df2823` | ported | `S3/VersioningDeleteMarker.cs` |
| `s3.versioning-enable` | `4df2823` | ported | `S3/VersioningEnable.cs` |
| `s3.versioning-get-specific-version` | `4df2823` | ported | `S3/VersioningGetSpecificVersion.cs` |
| `s3.versioning-produces-version-ids` | `4df2823` | ported | `S3/VersioningProducesVersionIds.cs` |
| `s3.versioning-suspended-null-version` | `4df2823` | ported | `S3/VersioningSuspendedNullVersion.cs` |
| `s3.versionless-annotation-behind-a-delete-marker-rejected` | `8105249` | ported | `S3/VersionlessAnnotationBehindADeleteMarkerRejected.cs` |
| `s3.versionless-delete-object-tagging-behind-a-delete-marker-rejected` | `5861b92` | ported | `S3/VersionlessDeleteObjectTaggingBehindADeleteMarkerRejected.cs` |
| `s3.virtual-hosted-and-path-style-clients-agree-on-an-objects-full-lifecycle` | `abd0811` | ported | `S3/VirtualHostedAndPathStyleClientsAgreeOnAnObjectsFullLifecycle.cs` |
| `s3.virtual-hosted-and-path-style-clients-refuse-a-nonexistent-bucket-identically` | `abd0811` | ported | `S3/VirtualHostedAndPathStyleClientsRefuseANonexistentBucketIdentically.cs` |
| `s3.virtual-hosted-and-path-style-putobject-if-match-preconditions-agree` | `abd0811` | ported | `S3/VirtualHostedAndPathStylePutobjectIfMatchPreconditionsAgree.cs` |
| `s3.website-endpoint-cname-in-own-zone-resolves-to-the-endpoint-addresses-and-an-unpublished-sibling-rejected-with-nxdomain` | `8105249` | not ported | Lambda functions, with IAM roles |
| `s3.website-endpoint-serves-index-and-error-documents-and-refuses-writes` | `4df2823` | ported | `S3/WebsiteEndpointServesIndexAndErrorDocumentsAndRefusesWrites.cs` |
| `s3.website-error-document-key-of-one-char-kept-after-empty-key-rejected` | `5861b92` | ported | `S3/WebsiteErrorDocumentKeyOfOneCharKeptAfterEmptyKeyRejected.cs` |
| `s3.write-offset-append-on-a-general-purpose-bucket-rejected-and-object-kept` | `8105249` | ported | `S3/WriteOffsetAppendOnAGeneralPurposeBucketRejectedAndObjectKept.cs` |

## behavioral/s3__sqs

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `s3__sqs.a-denied-put-creates-no-object-and-emits-no-notification` | `4df2823` | ported | `S3Sqs/ADeniedPutCreatesNoObjectAndEmitsNoNotification.cs` |
| `s3__sqs.an-aborted-multipart-upload-emits-no-object-created-notification` | `4df2823` | ported | `S3Sqs/AnAbortedMultipartUploadEmitsNoObjectCreatedNotification.cs` |
| `s3__sqs.bucket-notification-configurations-over-hundred-rejected` | `abd0811` | ported | `S3Sqs/BucketNotificationConfigurationsOverHundredRejected.cs` |
| `s3__sqs.deploy-s3-3-drift-versioning-suspended-out-of-band` | `4df2823` | not ported | CloudFormation stacks |
| `s3__sqs.deploy-s3-3-notification-nonexistent-queue-rollback-rejected` | `4df2823` | not ported | CloudFormation stacks |
| `s3__sqs.deploy-s3-3-notification-queue-without-policy-rollback-rejected` | `4df2823` | not ported | CloudFormation stacks |
| `s3__sqs.inline-tagging-and-canned-acl-on-write-withhold-tagging-and-acl-events` | `4df2823` | ported | `S3Sqs/InlineTaggingAndCannedAclOnWriteWithholdTaggingAndAclEvents.cs` |
| `s3__sqs.notification-destination-validation-rejects-unresolvable-queue` | `4df2823` | ported | `S3Sqs/NotificationDestinationValidationRejectsUnresolvableQueue.cs` |
| `s3__sqs.notification-nested-prefixes-for-one-event-rejected` | `5861b92` | ported | `S3Sqs/NotificationNestedPrefixesForOneEventRejected.cs` |
| `s3__sqs.notification-plus-in-prefix-filter-matches-a-space-in-the-key` | `5861b92` | ported | `S3Sqs/NotificationPlusInPrefixFilterMatchesASpaceInTheKey.cs` |
| `s3__sqs.notification-prefix-filter-url-decodes-before-key-matching` | `abd0811` | ported | `S3Sqs/NotificationPrefixFilterUrlDecodesBeforeKeyMatching.cs` |
| `s3__sqs.notification-suffix-ending-another-suffix-rejected` | `5861b92` | ported | `S3Sqs/NotificationSuffixEndingAnotherSuffixRejected.cs` |
| `s3__sqs.notification-suffix-only-rule-overlapping-prefix-only-rule-rejected` | `5861b92` | ported | `S3Sqs/NotificationSuffixOnlyRuleOverlappingPrefixOnlyRuleRejected.cs` |
| `s3__sqs.notification-unfiltered-rule-overlapping-prefixed-rule-rejected` | `5861b92` | ported | `S3Sqs/NotificationUnfilteredRuleOverlappingPrefixedRuleRejected.cs` |
| `s3__sqs.object-acl-put-event-reaches-only-its-queue` | `4df2823` | ported | `S3Sqs/ObjectAclPutEventReachesOnlyItsQueue.cs` |
| `s3__sqs.object-created-copy-event-reaches-only-its-queue` | `4df2823` | ported | `S3Sqs/ObjectCreatedCopyEventReachesOnlyItsQueue.cs` |
| `s3__sqs.object-created-notification-to-a-fifo-queue-rejected-while-a-standard-queue-delivers` | `5861b92` | ported | `S3Sqs/ObjectCreatedNotificationToAFifoQueueRejectedWhileAStandardQueueDelivers.cs` |
| `s3__sqs.object-restore-completed-notification-follows-the-restore-post` | `5861b92` | ported | `S3Sqs/ObjectRestoreCompletedNotificationFollowsTheRestorePost.cs` |
| `s3__sqs.object-tagging-delete-event-reaches-only-its-queue` | `4df2823` | ported | `S3Sqs/ObjectTaggingDeleteEventReachesOnlyItsQueue.cs` |
| `s3__sqs.object-tagging-put-event-reaches-only-its-queue` | `4df2823` | ported | `S3Sqs/ObjectTaggingPutEventReachesOnlyItsQueue.cs` |
| `s3__sqs.overlapping-object-tagging-wildcard-configuration-rejected` | `4df2823` | ported | `S3Sqs/OverlappingObjectTaggingWildcardConfigurationRejected.cs` |
| `s3__sqs.queue-notification-with-no-event-types-rejected` | `5861b92` | ported | `S3Sqs/QueueNotificationWithNoEventTypesRejected.cs` |
| `s3__sqs.s3-event-times-delivered-to-sqs-carry-millisecond-precision` | `5861b92` | ported | `S3Sqs/S3EventTimesDeliveredToSqsCarryMillisecondPrecision.cs` |
| `s3__sqs.s3-notification-disjoint-prefix-routes-only-matching-queue` | `4df2823` | ported | `S3Sqs/S3NotificationDisjointPrefixRoutesOnlyMatchingQueue.cs` |
| `s3__sqs.s3-notification-to-aws-managed-key-queue-rejected` | `5861b92` | ported | `S3Sqs/S3NotificationToAwsManagedKeyQueueRejected.cs` |
| `s3__sqs.s3-object-created-put-subscription-withholds-the-multipart-completion-event` | `4df2823` | ported | `S3Sqs/S3ObjectCreatedPutSubscriptionWithholdsTheMultipartCompletionEvent.cs` |
| `s3__sqs.s3-object-removed-delete-subscription-withholds-the-delete-marker-event` | `4df2823` | ported | `S3Sqs/S3ObjectRemovedDeleteSubscriptionWithholdsTheDeleteMarkerEvent.cs` |
| `s3__sqs.s3-sequencer-is-the-only-total-order-over-one-key` | `4df2823` | ported | `S3Sqs/S3SequencerIsTheOnlyTotalOrderOverOneKey.cs` |
| `s3__sqs.source-ip-deny-on-the-uploader-address-rejects-a-direct-send-yet-admits-the-object-created-event` | `f50b34c` | ported | `S3Sqs/SourceIpDenyOnTheUploaderAddressRejectsADirectSendYetAdmitsTheObjectCreatedEvent.cs` |

## behavioral/s3__sns__sqs

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `s3__sns__sqs.notification-config-queue-and-topic-filters-roundtrip-and-delivery` | `abd0811` | ported | `S3SnsSqs/NotificationConfigQueueAndTopicFiltersRoundtripAndDelivery.cs` |
| `s3__sns__sqs.object-created-event-fans-out-to-every-topic-subscriber` | `f50b34c` | ported | `S3SnsSqs/ObjectCreatedEventFansOutToEveryTopicSubscriber.cs` |
| `s3__sns__sqs.object-created-event-outside-a-removed-only-topic-configuration-reaches-no-subscriber` | `f50b34c` | ported | `S3SnsSqs/ObjectCreatedEventOutsideARemovedOnlyTopicConfigurationReachesNoSubscriber.cs` |
| `s3__sns__sqs.s3-notification-without-topic-policy-rejected` | `4df2823` | ported | `S3SnsSqs/S3NotificationWithoutTopicPolicyRejected.cs` |
| `s3__sns__sqs.s3-object-created-notifies-sns` | `4df2823` | ported | `S3SnsSqs/S3ObjectCreatedNotifiesSns.cs` |
| `s3__sns__sqs.s3-sns-filter-policy-needs-messagebody-scope-without-attributes` | `5861b92` | ported | `S3SnsSqs/S3SnsFilterPolicyNeedsMessagebodyScopeWithoutAttributes.cs` |

## behavioral/events__s3__sqs

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `events__s3__sqs.a-post-object-upload-is-withheld-from-a-putobject-scoped-rule` | `4df2823` | ported | `EventsS3Sqs/APostObjectUploadIsWithheldFromAPutobjectScopedRule.cs` |
| `events__s3__sqs.cfn-s3-eventbridge-sqs-deploy` | `4df2823` | not ported | CloudFormation stacks |
| `events__s3__sqs.default-bus-rule-arn-from-put-rule-is-the-source-arn-and-a-bus-qualified-form-is-not` | `f50b34c` | ported | `EventsS3Sqs/DefaultBusRuleArnFromPutRuleIsTheSourceArnAndABusQualifiedFormIsNot.cs` |
| `events__s3__sqs.eventbridge-dlq-on-target-failure` | `4df2823` | known gap: EventBridgeUngrantedTargets | `EventsS3Sqs/EventbridgeDlqOnTargetFailure.cs` |
| `events__s3__sqs.eventbridge-fanout-multiple-sqs-targets` | `4df2823` | ported | `EventsS3Sqs/EventbridgeFanoutMultipleSqsTargets.cs` |
| `events__s3__sqs.eventbridge-fifo-queue-target-arn` | `4df2823` | ported | `EventsS3Sqs/EventbridgeFifoQueueTargetArn.cs` |
| `events__s3__sqs.eventbridge-full-envelope-fields-sqs` | `4df2823` | ported | `EventsS3Sqs/EventbridgeFullEnvelopeFieldsSqs.cs` |
| `events__s3__sqs.eventbridge-input-transformer-sqs` | `4df2823` | ported | `EventsS3Sqs/EventbridgeInputTransformerSqs.cs` |
| `events__s3__sqs.eventbridge-pattern-filtering-sqs` | `4df2823` | ported | `EventsS3Sqs/EventbridgePatternFilteringSqs.cs` |
| `events__s3__sqs.eventbridge-put-targets-invalid-queue-arn-rejected` | `4df2823` | ported | `EventsS3Sqs/EventbridgePutTargetsInvalidQueueArnRejected.cs` |
| `events__s3__sqs.eventbridge-rule-to-sqs-target` | `4df2823` | ported | `EventsS3Sqs/EventbridgeRuleToSqsTarget.cs` |
| `events__s3__sqs.eventbridge-target-without-queue-policy-silently-fails` | `4df2823` | known gap: EventBridgeUngrantedTargets | `EventsS3Sqs/EventbridgeTargetWithoutQueuePolicySilentlyFails.cs` |
| `events__s3__sqs.object-restore-completed-reaches-eventbridge-with-expiry-and-source-class` | `5861b92` | ported | `EventsS3Sqs/ObjectRestoreCompletedReachesEventbridgeWithExpiryAndSourceClass.cs` |
| `events__s3__sqs.object-restore-initiated-and-tags-added-carry-their-own-detail-types` | `4df2823` | ported | `EventsS3Sqs/ObjectRestoreInitiatedAndTagsAddedCarryTheirOwnDetailTypes.cs` |
| `events__s3__sqs.object-restore-initiated-names-the-source-storage-class` | `5861b92` | ported | `EventsS3Sqs/ObjectRestoreInitiatedNamesTheSourceStorageClass.cs` |
| `events__s3__sqs.obs-s3-3-acl-rejected-under-bucket-owner-enforced-emits-no-event` | `4df2823` | ported | `EventsS3Sqs/ObsS33AclRejectedUnderBucketOwnerEnforcedEmitsNoEvent.cs` |
| `events__s3__sqs.obs-s3-3-copy-object-reaches-both-paths-with-copy-reason` | `4df2823` | ported | `EventsS3Sqs/ObsS33CopyObjectReachesBothPathsWithCopyReason.cs` |
| `events__s3__sqs.obs-s3-3-copy-scoped-routes-withhold-a-plain-put` | `4df2823` | ported | `EventsS3Sqs/ObsS33CopyScopedRoutesWithholdAPlainPut.cs` |
| `events__s3__sqs.obs-s3-3-object-acl-put-reaches-both-paths` | `4df2823` | ported | `EventsS3Sqs/ObsS33ObjectAclPutReachesBothPaths.cs` |
| `events__s3__sqs.obs-s3-3-object-tagging-put-and-delete-reach-both-paths` | `4df2823` | ported | `EventsS3Sqs/ObsS33ObjectTaggingPutAndDeleteReachBothPaths.cs` |
| `events__s3__sqs.obs-s3-3-tags-deleted-withheld-from-tags-added-routes` | `4df2823` | ported | `EventsS3Sqs/ObsS33TagsDeletedWithheldFromTagsAddedRoutes.cs` |
| `events__s3__sqs.obs-s3-3-versioned-delete-marker-and-version-delete-reach-both-paths` | `4df2823` | ported | `EventsS3Sqs/ObsS33VersionedDeleteMarkerAndVersionDeleteReachBothPaths.cs` |
| `events__s3__sqs.put-object-retention-reaches-eventbridge-as-object-retention-updated` | `5861b92` | ported | `EventsS3Sqs/PutObjectRetentionReachesEventbridgeAsObjectRetentionUpdated.cs` |
| `events__s3__sqs.removing-eventbridge-configuration-withholds-envelope-but-native-queue-still-delivers` | `4df2823` | ported | `EventsS3Sqs/RemovingEventbridgeConfigurationWithholdsEnvelopeButNativeQueueStillDelivers.cs` |
| `events__s3__sqs.rule-names-by-target-are-exactly-the-rules-whose-s3-events-reach-that-queue` | `f50b34c` | ported | `EventsS3Sqs/RuleNamesByTargetAreExactlyTheRulesWhoseS3EventsReachThatQueue.cs` |
| `events__s3__sqs.s3-event-message-format-fields` | `4df2823` | ported | `EventsS3Sqs/S3EventMessageFormatFields.cs` |
| `events__s3__sqs.s3-event-wrong-type-not-delivered` | `4df2823` | ported | `EventsS3Sqs/S3EventWrongTypeNotDelivered.cs` |
| `events__s3__sqs.s3-eventbridge-not-enabled-no-delivery` | `4df2823` | ported | `EventsS3Sqs/S3EventbridgeNotEnabledNoDelivery.cs` |
| `events__s3__sqs.s3-eventbridge-to-sqs` | `4df2823` | ported | `EventsS3Sqs/S3EventbridgeToSqs.cs` |
| `events__s3__sqs.s3-multi-event-type-routing-sqs` | `4df2823` | ported | `EventsS3Sqs/S3MultiEventTypeRoutingSqs.cs` |
| `events__s3__sqs.s3-notification-to-sqs-direct` | `4df2823` | ported | `EventsS3Sqs/S3NotificationToSqsDirect.cs` |
| `events__s3__sqs.s3-notification-without-queue-policy-fails` | `4df2823` | ported | `EventsS3Sqs/S3NotificationWithoutQueuePolicyFails.cs` |
| `events__s3__sqs.s3-queue-notification-filter-delivers-only-matching-url-encoded-keys` | `4df2823` | ported | `EventsS3Sqs/S3QueueNotificationFilterDeliversOnlyMatchingUrlEncodedKeys.cs` |
| `events__s3__sqs.s3-queue-notification-names-copy-multipart-and-delete-events` | `4df2823` | ported | `EventsS3Sqs/S3QueueNotificationNamesCopyMultipartAndDeleteEvents.cs` |
| `events__s3__sqs.sqs-policy-wrong-source-arn-blocks-delivery` | `4df2823` | ported | `EventsS3Sqs/SqsPolicyWrongSourceArnBlocksDelivery.cs` |
| `events__s3__sqs.sqs-queue-policy-sourcearn-scoping` | `4df2823` | ported | `EventsS3Sqs/SqsQueuePolicySourcearnScoping.cs` |
| `events__s3__sqs.xsvc-s3-1-acl-update-and-tag-delete-route-to-their-own-rules` | `4df2823` | ported | `EventsS3Sqs/XsvcS31AclUpdateAndTagDeleteRouteToTheirOwnRules.cs` |
| `events__s3__sqs.xsvc-s3-1-input-transformer-renders-s3-uri-not-envelope` | `4df2823` | ported | `EventsS3Sqs/XsvcS31InputTransformerRendersS3UriNotEnvelope.cs` |
| `events__s3__sqs.xsvc-s3-1-key-anything-but-filter-withholds-excluded-keys` | `4df2823` | ported | `EventsS3Sqs/XsvcS31KeyAnythingButFilterWithholdsExcludedKeys.cs` |
| `events__s3__sqs.xsvc-s3-1-key-prefix-filter-withholds-near-miss-keys` | `4df2823` | ported | `EventsS3Sqs/XsvcS31KeyPrefixFilterWithholdsNearMissKeys.cs` |
| `events__s3__sqs.xsvc-s3-1-key-suffix-filter-withholds-near-miss-keys` | `4df2823` | ported | `EventsS3Sqs/XsvcS31KeySuffixFilterWithholdsNearMissKeys.cs` |
| `events__s3__sqs.xsvc-s3-1-size-numeric-range-filter-withholds-out-of-range-objects` | `4df2823` | ported | `EventsS3Sqs/XsvcS31SizeNumericRangeFilterWithholdsOutOfRangeObjects.cs` |
| `events__s3__sqs.xsvc-s3-1-versioned-delete-emits-object-deleted-with-deletion-type` | `4df2823` | ported | `EventsS3Sqs/XsvcS31VersionedDeleteEmitsObjectDeletedWithDeletionType.cs` |

## behavioral/events__s3

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `events__s3.s3-object-created-event-reaches-the-rule-queue-with-the-key-size-and-etag` | `8105249` | ported | `EventsS3/S3ObjectCreatedEventReachesTheRuleQueueWithTheKeySizeAndEtag.cs` |

## behavioral/events__sns__sqs

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `events__sns__sqs.input-transformer-multi-line-template-reaches-the-queue-as-the-sns-message` | `5861b92` | ported | `EventsSnsSqs/InputTransformerMultiLineTemplateReachesTheQueueAsTheSnsMessage.cs` |
| `events__sns__sqs.topic-policy-source-arn-withholds-a-sibling-rules-delivery-until-named` | `5861b92` | ported | `EventsSnsSqs/TopicPolicySourceArnWithholdsASiblingRulesDeliveryUntilNamed.cs` |

## behavioral/iam

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `iam.abac-resource-tag-must-match-principal-tag-on-a-real-signed-call` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.absent-condition-key-denied-unless-ifexists-forallvalues-or-null` | `abd0811` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.access-key-last-used-tracks-usage` | `4df2823` | ported | `Iam/AccessKeyLastUsedTracksUsage.cs` |
| `iam.access-key-limit-concurrency` | `4df2823` | ported | `Iam/AccessKeyLimitConcurrency.cs` |
| `iam.account-password-policy-lifecycle` | `4df2823` | not ported | IAM login profiles and the password policy (not implemented yet) |
| `iam.account-properties-toggle-persists` | `4df2823` | not ported | IAM account aliases and settings (not implemented yet) |
| `iam.account-summary-reflects-resource-counts` | `4df2823` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.account-summary-server-side-aggregation-reflects-resource-counts` | `4df2823` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.acquire-role-changed-value-keeps-first-rendering` | `763441b` | not ported | IAM workload identity (not implemented yet) |
| `iam.action-wildcard-prefix-match-enforced-on-a-real-signed-call` | `4df2823` | not ported | IAM login profiles and the password policy (not implemented yet) |
| `iam.add-client-id-duplicate-idempotent-dedup` | `4df2823` | not ported | IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) |
| `iam.add-remove-user-from-group` | `4df2823` | ported | `Iam/AddRemoveUserFromGroup.cs` |
| `iam.add-role-to-instance-profile` | `4df2823` | ported | `Iam/AddRoleToInstanceProfile.cs` |
| `iam.asgeni-get-unknown-instance-profile-rejected` | `5861b92` | not ported | EC2 and Systems Manager |
| `iam.asgeni-instance-profile-resolves-role-with-secrets-only-inline-policy` | `5861b92` | not ported | EC2 and Systems Manager |
| `iam.asgeni-simulate-secrets-only-role-eni-actions-denied` | `5861b92` | not ported | IAM policy simulator (not implemented yet) |
| `iam.asgssh-role-in-instance-profile-delete-rejected` | `5861b92` | ported | `Iam/AsgsshRoleInInstanceProfileDeleteRejected.cs` |
| `iam.assumed-role-session-is-authorized-by-the-role-policy` | `4df2823` | ported | `Iam/AssumedRoleSessionIsAuthorizedByTheRolePolicy.cs` |
| `iam.attach-group-policy-well-formed-nonexistent-rejected` | `abd0811` | ported | `Iam/AttachGroupPolicyWellFormedNonexistentRejected.cs` |
| `iam.attach-list-group-policies` | `4df2823` | ported | `Iam/AttachListGroupPolicies.cs` |
| `iam.attach-list-role-policies` | `4df2823` | ported | `Iam/AttachListRolePolicies.cs` |
| `iam.attach-list-user-policies` | `4df2823` | ported | `Iam/AttachListUserPolicies.cs` |
| `iam.attach-role-and-group-policy-unknown-aws-managed-arn-rejected` | `5861b92` | ported | `Iam/AttachRoleAndGroupPolicyUnknownAwsManagedArnRejected.cs` |
| `iam.attach-same-managed-policy-twice-is-idempotent` | `4df2823` | ported | `Iam/AttachSameManagedPolicyTwiceIsIdempotent.cs` |
| `iam.attachment-count-increments` | `4df2823` | ported | `Iam/AttachmentCountIncrements.cs` |
| `iam.bucket-policy-grant-to-role-session-or-account-under-a-boundary-or-session-policy` | `5861b92` | ported | `Iam/BucketPolicyGrantToRoleSessionOrAccountUnderABoundaryOrSessionPolicy.cs` |
| `iam.change-password-empty-old-password-rejected` | `8105249` | not ported | IAM login profiles and the password policy (not implemented yet) |
| `iam.change-password-invalid-user-type-rejected` | `4df2823` | not ported | IAM login profiles and the password policy (not implemented yet) |
| `iam.change-password-new-password-over-128-chars-rejected` | `8105249` | not ported | IAM login profiles and the password policy (not implemented yet) |
| `iam.change-password-old-password-outside-latin1-rejected` | `8105249` | not ported | IAM login profiles and the password policy (not implemented yet) |
| `iam.change-password-old-password-over-128-chars-rejected` | `f50b34c` | not ported | IAM login profiles and the password policy (not implemented yet) |
| `iam.change-password-requires-valid-old-password` | `4df2823` | not ported | IAM login profiles and the password policy (not implemented yet) |
| `iam.change-password-updates-login-profile` | `4df2823` | not ported | IAM login profiles and the password policy (not implemented yet) |
| `iam.cli-iam-role-lifecycle` | `4df2823` | ported | `Iam/CliIamRoleLifecycle.cs` |
| `iam.concurrent-add-client-id-race-consistent-final-state` | `4df2823` | not ported | IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) |
| `iam.concurrent-instance-profile-tag-update-conflict` | `4df2823` | ported | `Iam/ConcurrentInstanceProfileTagUpdateConflict.cs` |
| `iam.concurrent-oidc-thumbprint-update-conflict` | `4df2823` | not ported | IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) |
| `iam.concurrent-resync-mfa-device-race-rejected` | `4df2823` | not ported | IAM MFA devices (not implemented yet) |
| `iam.concurrent-role-creation-race` | `4df2823` | ported | `Iam/ConcurrentRoleCreationRace.cs` |
| `iam.concurrent-saml-provider-update-conflict` | `4df2823` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `iam.concurrent-tag-oidc-provider-optimistic-lock` | `4df2823` | not ported | IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) |
| `iam.concurrent-update-saml-provider-race-accepted` | `4df2823` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `iam.condition-key-flips-a-real-authorization-decision` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.condition-key-presence-per-service-through-null-session-policies` | `5861b92` | not ported | KMS keys |
| `iam.container-and-instance-role-managed-policies-resolve-by-form` | `5861b92` | ported | `Iam/ContainerAndInstanceRoleManagedPoliciesResolveByForm.cs` |
| `iam.context-keys-for-custom-policy-document-length-bounds` | `8105249` | not ported | IAM policy simulator (not implemented yet) |
| `iam.create-access-key-quota-exceeded-rejected` | `4df2823` | ported | `Iam/CreateAccessKeyQuotaExceededRejected.cs` |
| `iam.create-delete-group` | `4df2823` | ported | `Iam/CreateDeleteGroup.cs` |
| `iam.create-duplicate-role` | `4df2823` | ported | `Iam/CreateDuplicateRole.cs` |
| `iam.create-duplicate-user` | `4df2823` | ported | `Iam/CreateDuplicateUser.cs` |
| `iam.create-get-instance-profile` | `4df2823` | ported | `Iam/CreateGetInstanceProfile.cs` |
| `iam.create-get-policy` | `4df2823` | ported | `Iam/CreateGetPolicy.cs` |
| `iam.create-get-role` | `4df2823` | ported | `Iam/CreateGetRole.cs` |
| `iam.create-get-user` | `4df2823` | ported | `Iam/CreateGetUser.cs` |
| `iam.create-login-profile-session-duration-out-of-range-rejected` | `f50b34c` | not ported | IAM login profiles and the password policy (not implemented yet) |
| `iam.create-oidc-provider-with-both-subject-type-forms-rejected` | `f50b34c` | not ported | IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) |
| `iam.create-open-id-connect-provider-duplicate-url-rejected` | `4df2823` | not ported | IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) |
| `iam.create-policy-whitespace-past-model-document-length-accepted` | `8105249` | ported | `Iam/CreatePolicyWhitespacePastModelDocumentLengthAccepted.cs` |
| `iam.create-role-permissions-boundary-nonexistent-arn-rejected` | `abd0811` | ported | `Iam/CreateRolePermissionsBoundaryNonexistentArnRejected.cs` |
| `iam.create-role-reserved-service-role-path-and-name` | `5861b92` | not ported | IAM service-linked roles (not implemented yet) |
| `iam.create-role-with-description` | `4df2823` | ported | `Iam/CreateRoleWithDescription.cs` |
| `iam.create-role-with-tags` | `4df2823` | ported | `Iam/CreateRoleWithTags.cs` |
| `iam.create-service-linked-role-for-elasticfilesystem-with-a-custom-suffix-rejected` | `f50b34c` | not ported | IAM service-linked roles (not implemented yet) |
| `iam.create-service-linked-role-for-replicator-lambda-with-a-custom-suffix-rejected` | `f50b34c` | not ported | IAM service-linked roles (not implemented yet) |
| `iam.create-service-linked-role-for-vpcorigin-cloudfront-with-a-custom-suffix-rejected` | `f50b34c` | not ported | IAM service-linked roles (not implemented yet) |
| `iam.create-service-linked-role-unsupported-service-rejected` | `4df2823` | not ported | IAM service-linked roles (not implemented yet) |
| `iam.create-user-permissions-boundary-nonexistent-arn-rejected` | `abd0811` | ported | `Iam/CreateUserPermissionsBoundaryNonexistentArnRejected.cs` |
| `iam.create-virtual-mfa-device-duplicate-name-different-path-rejected` | `4df2823` | not ported | IAM MFA devices (not implemented yet) |
| `iam.create-workload-identity-template-malformed-attestation-policy-rejected` | `8105249` | not ported | IAM workload identity (not implemented yet) |
| `iam.creator-boundary-condition-create-role-without-required-boundary-denied` | `8105249` | ported | `Iam/CreatorBoundaryConditionCreateRoleWithoutRequiredBoundaryDenied.cs` |
| `iam.creator-boundary-condition-create-user-without-required-boundary-denied` | `8105249` | ported | `Iam/CreatorBoundaryConditionCreateUserWithoutRequiredBoundaryDenied.cs` |
| `iam.creator-boundary-condition-put-user-boundary-to-other-policy-denied` | `8105249` | ported | `Iam/CreatorBoundaryConditionPutUserBoundaryToOtherPolicyDenied.cs` |
| `iam.credential-report-ready-then-expires` | `4df2823` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.credential-report-ttl-expiry-requires-regeneration` | `4df2823` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.current-time-date-condition-window-denied-outside` | `abd0811` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.deactivate-mfa-device-not-enrolled-rejected` | `abd0811` | not ported | IAM MFA devices (not implemented yet) |
| `iam.default-policy-version-selects-the-enforced-decision` | `4df2823` | ported | `Iam/DefaultPolicyVersionSelectsTheEnforcedDecision.cs` |
| `iam.delegation-request-workflow-lifecycle` | `4df2823` | not ported | IAM workload identity (not implemented yet) |
| `iam.delete-account-password-policy` | `4df2823` | not ported | IAM login profiles and the password policy (not implemented yet) |
| `iam.delete-aws-managed-policy-rejected` | `8105249` | ported | `Iam/DeleteAwsManagedPolicyRejected.cs` |
| `iam.delete-group-with-inline-policy-rejected` | `4df2823` | ported | `Iam/DeleteGroupWithInlinePolicyRejected.cs` |
| `iam.delete-group-with-member-conflict-rejected` | `4df2823` | ported | `Iam/DeleteGroupWithMemberConflictRejected.cs` |
| `iam.delete-group-with-members` | `4df2823` | ported | `Iam/DeleteGroupWithMembers.cs` |
| `iam.delete-instance-profile` | `4df2823` | ported | `Iam/DeleteInstanceProfile.cs` |
| `iam.delete-instance-profile-with-role` | `4df2823` | ported | `Iam/DeleteInstanceProfileWithRole.cs` |
| `iam.delete-login-profile-nonexistent-rejected` | `4df2823` | not ported | IAM login profiles and the password policy (not implemented yet) |
| `iam.delete-permissions-boundary-nonexistent-404` | `4df2823` | ported | `Iam/DeletePermissionsBoundaryNonexistent404.cs` |
| `iam.delete-permissions-boundary-service-linked-role-rejected` | `4df2823` | not ported | IAM service-linked roles (not implemented yet) |
| `iam.delete-policy` | `4df2823` | ported | `Iam/DeletePolicy.cs` |
| `iam.delete-policy-conflict-while-attached-rejected` | `4df2823` | ported | `Iam/DeletePolicyConflictWhileAttachedRejected.cs` |
| `iam.delete-policy-refused-while-it-bounds-a-role-until-the-boundary-is-removed` | `4df2823` | ported | `Iam/DeletePolicyRefusedWhileItBoundsARoleUntilTheBoundaryIsRemoved.cs` |
| `iam.delete-policy-version` | `4df2823` | ported | `Iam/DeletePolicyVersion.cs` |
| `iam.delete-policy-while-attached` | `4df2823` | ported | `Iam/DeletePolicyWhileAttached.cs` |
| `iam.delete-role` | `4df2823` | ported | `Iam/DeleteRole.cs` |
| `iam.delete-role-inline-policy` | `4df2823` | ported | `Iam/DeleteRoleInlinePolicy.cs` |
| `iam.delete-role-refused-until-every-attached-policy-is-detached` | `4df2823` | ported | `Iam/DeleteRoleRefusedUntilEveryAttachedPolicyIsDetached.cs` |
| `iam.delete-role-with-attached-policy` | `4df2823` | ported | `Iam/DeleteRoleWithAttachedPolicy.cs` |
| `iam.delete-role-with-inline-policy` | `4df2823` | ported | `Iam/DeleteRoleWithInlinePolicy.cs` |
| `iam.delete-user` | `4df2823` | ported | `Iam/DeleteUser.cs` |
| `iam.delete-user-in-group` | `4df2823` | ported | `Iam/DeleteUserInGroup.cs` |
| `iam.delete-user-with-enabled-mfa-device-rejected` | `5861b92` | not ported | IAM MFA devices (not implemented yet) |
| `iam.delete-user-with-only-an-inactive-access-key-rejected` | `5861b92` | ported | `Iam/DeleteUserWithOnlyAnInactiveAccessKeyRejected.cs` |
| `iam.delete-user-with-ssh-public-key-rejected` | `5861b92` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.delete-with-dependents-returns-deleteconflict` | `4df2823` | not ported | IAM MFA devices (not implemented yet) |
| `iam.deny-not-principal-levels-in-queue-and-bucket-policies` | `5861b92` | ported | `Iam/DenyNotPrincipalLevelsInQueueAndBucketPolicies.cs` |
| `iam.deny-notaction-complement-enforced-on-a-real-signed-call` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.deploy-iam-managed-policy-cloudformation-stack-delete-cascades` | `4df2823` | not ported | CloudFormation stacks |
| `iam.deploy-iam-managed-policy-via-cloudformation-attaches-and-enforces` | `4df2823` | not ported | CloudFormation stacks |
| `iam.deploy-iam-role-cloudformation-malformed-trust-policy-rejected` | `4df2823` | not ported | CloudFormation stacks |
| `iam.deploy-iam-role-cloudformation-stack-update-changes-trust-policy` | `4df2823` | not ported | CloudFormation stacks |
| `iam.deploy-iam-role-via-cloudformation-trust-policy-enforced` | `4df2823` | not ported | CloudFormation stacks |
| `iam.deploy-iam-user-cfn-delete-removes-user-with-login-profile` | `4df2823` | not ported | CloudFormation stacks |
| `iam.deploy-iam-user-cfn-path-update-preserves-user-id` | `4df2823` | not ported | CloudFormation stacks |
| `iam.deploy-iam-user-cloudformation-stack-update-replaces-inline-policy` | `4df2823` | not ported | CloudFormation stacks |
| `iam.deploy-iam-user-with-inline-policy-via-cloudformation` | `4df2823` | not ported | CloudFormation stacks |
| `iam.detach-not-attached-policy` | `4df2823` | ported | `Iam/DetachNotAttachedPolicy.cs` |
| `iam.detach-role-policy` | `4df2823` | ported | `Iam/DetachRolePolicy.cs` |
| `iam.duplicate-create-returns-entityalreadyexists` | `4df2823` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `iam.duplicate-role-name-across-regional-clients-rejected` | `4df2823` | ported | `Iam/DuplicateRoleNameAcrossRegionalClientsRejected.cs` |
| `iam.duplicate-upload-returns-specific-duplicate-errors` | `4df2823` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.e2e-oidc-add-client-id-to-deleted-provider-rejected` | `4df2823` | not ported | IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) |
| `iam.e2e-oidc-client-id-federation-workflow` | `4df2823` | not ported | IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) |
| `iam.e2e-oidc-invalid-url-scheme-rejected` | `4df2823` | not ported | IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) |
| `iam.e2e-saml-provider-role-trust-federation-flow` | `4df2823` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `iam.e2e-service-role-setup` | `4df2823` | ported | `Iam/E2eServiceRoleSetup.cs` |
| `iam.enable-mfa-device-already-enrolled-rejected` | `4df2823` | not ported | IAM MFA devices (not implemented yet) |
| `iam.enable-mfa-device-non-digit-code-rejected` | `8105249` | not ported | IAM MFA devices (not implemented yet) |
| `iam.enable-mfa-device-second-code-length-bound` | `8105249` | not ported | IAM MFA devices (not implemented yet) |
| `iam.enable-mfa-device-wrong-code-rejected` | `4df2823` | not ported | IAM MFA devices (not implemented yet) |
| `iam.entity-name-length-and-charset-rejected` | `4df2823` | ported | `Iam/EntityNameLengthAndCharsetRejected.cs` |
| `iam.entity-temporarily-unmodifiable-enforced` | `4df2823` | not ported | IAM MFA devices (not implemented yet) |
| `iam.explicit-deny-blocks-a-real-signed-call-and-is-scoped` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.generate-credential-report` | `4df2823` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.generate-service-last-accessed-details` | `4df2823` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.get-account-authorization-details` | `4df2823` | ported | `Iam/GetAccountAuthorizationDetails.cs` |
| `iam.get-account-properties` | `4df2823` | not ported | IAM account aliases and settings (not implemented yet) |
| `iam.get-account-summary` | `4df2823` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.get-aws-managed-policy-metadata-and-default-version` | `4df2823` | ported | `Iam/GetAwsManagedPolicyMetadataAndDefaultVersion.cs` |
| `iam.get-context-keys-for-custom-policy` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.get-context-keys-for-principal-policy` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.get-credential-report` | `4df2823` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.get-group-lists-members` | `4df2823` | ported | `Iam/GetGroupListsMembers.cs` |
| `iam.get-human-readable-summary` | `4df2823` | not ported | IAM delegation requests (not implemented yet) |
| `iam.get-human-readable-summary-contract` | `4df2823` | not ported | IAM delegation requests (not implemented yet) |
| `iam.get-instance-profile-contract` | `4df2823` | ported | `Iam/GetInstanceProfileContract.cs` |
| `iam.get-login-profile-returns-create-settings` | `f50b34c` | not ported | IAM login profiles and the password policy (not implemented yet) |
| `iam.get-nonexistent-entity-returns-nosuchentity` | `4df2823` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `iam.get-nonexistent-inline-policy-returns-nosuchentity` | `4df2823` | not ported | IAM login profiles and the password policy (not implemented yet) |
| `iam.get-nonexistent-role` | `4df2823` | ported | `Iam/GetNonexistentRole.cs` |
| `iam.get-nonexistent-user` | `4df2823` | ported | `Iam/GetNonexistentUser.cs` |
| `iam.get-open-id-connect-provider-contract` | `4df2823` | not ported | Cognito user or identity pools |
| `iam.get-outbound-web-identity-federation-info` | `4df2823` | not ported | IAM outbound web identity federation (not implemented yet) |
| `iam.get-outbound-web-identity-federation-info-contract` | `4df2823` | not ported | IAM outbound web identity federation (not implemented yet) |
| `iam.get-policy-and-version-on-service-role-path-managed-policies` | `abd0811` | ported | `Iam/GetPolicyAndVersionOnServiceRolePathManagedPolicies.cs` |
| `iam.get-policy-returns-tags-list-policies-omits-them` | `4df2823` | ported | `Iam/GetPolicyReturnsTagsListPoliciesOmitsThem.cs` |
| `iam.get-policy-version-document` | `4df2823` | ported | `Iam/GetPolicyVersionDocument.cs` |
| `iam.get-role-outside-the-callers-grant-hides-whether-the-role-exists-rejected` | `f50b34c` | ported | `Iam/GetRoleOutsideTheCallersGrantHidesWhetherTheRoleExistsRejected.cs` |
| `iam.get-role-policy-contract` | `4df2823` | ported | `Iam/GetRolePolicyContract.cs` |
| `iam.get-role-returns-tags-list-roles-omits-them` | `4df2823` | ported | `Iam/GetRoleReturnsTagsListRolesOmitsThem.cs` |
| `iam.get-role-template-version` | `4df2823` | not ported | IAM workload identity (not implemented yet) |
| `iam.get-role-template-version-contract` | `4df2823` | not ported | IAM workload identity (not implemented yet) |
| `iam.get-saml-provider-returns-create-settings` | `f50b34c` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `iam.get-service-last-accessed-details` | `4df2823` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.get-service-last-accessed-details-contract` | `4df2823` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.get-service-last-accessed-details-with-entities` | `4df2823` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.get-service-last-accessed-details-with-entities-contract` | `4df2823` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.get-ssh-public-key-unrecognized-encoding-rejected` | `4df2823` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.get-user-policy-contract` | `4df2823` | ported | `Iam/GetUserPolicyContract.cs` |
| `iam.global-role-visible-from-every-regional-client` | `4df2823` | ported | `Iam/GlobalRoleVisibleFromEveryRegionalClient.cs` |
| `iam.granting-policies-for-deleted-group-rejected` | `8105249` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.granting-policies-track-current-attachments-and-versions` | `8105249` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.group-access-report-lists-only-group-policy-services` | `8105249` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.group-at-policy-cap-reattach-of-attached-policy-succeeds` | `8105249` | ported | `Iam/GroupAtPolicyCapReattachOfAttachedPolicySucceeds.cs` |
| `iam.group-eleventh-managed-policy-attach-rejected-at-fixed-quota` | `8105249` | ported | `Iam/GroupEleventhManagedPolicyAttachRejectedAtFixedQuota.cs` |
| `iam.group-inline-policy-lifecycle` | `4df2823` | ported | `Iam/GroupInlinePolicyLifecycle.cs` |
| `iam.group-last-accessed-report-lists-only-group-members` | `f50b34c` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.group-lifecycle-crud` | `4df2823` | ported | `Iam/GroupLifecycleCrud.cs` |
| `iam.group-membership-authorizes-a-real-signed-call` | `5861b92` | ported | `Iam/GroupMembershipAuthorizesARealSignedCall.cs` |
| `iam.group-policy-explicit-deny-overrides-the-users-own-allow` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.group-service-access-report-lists-services-its-own-policies-grant` | `8105249` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.human-readable-summary-reflects-policy` | `4df2823` | not ported | IAM delegation requests (not implemented yet) |
| `iam.human-readable-summary-unknown-entity-rejected` | `4df2823` | not ported | IAM delegation requests (not implemented yet) |
| `iam.iam-access-key-crud` | `4df2823` | ported | `Iam/IamAccessKeyCrud.cs` |
| `iam.iam-bound-deep-iam-3-group-inline-policy-over-5120-significant-chars-rejected` | `4df2823` | ported | `Iam/IamBoundDeepIam3GroupInlinePolicyOver5120SignificantCharsRejected.cs` |
| `iam.iam-bound-deep-iam-3-list-users-pagination-mutation-ahead-of-cursor-no-duplicate-no-lost-survivor` | `4df2823` | ported | `Iam/IamBoundDeepIam3ListUsersPaginationMutationAheadOfCursorNoDuplicateNoLostSurvivor.cs` |
| `iam.iam-bound-deep-iam-3-managed-policy-create-over-6144-significant-chars-rejected` | `4df2823` | ported | `Iam/IamBoundDeepIam3ManagedPolicyCreateOver6144SignificantCharsRejected.cs` |
| `iam.iam-bound-deep-iam-3-managed-policy-version-over-6144-significant-chars-rejected` | `4df2823` | ported | `Iam/IamBoundDeepIam3ManagedPolicyVersionOver6144SignificantCharsRejected.cs` |
| `iam.iam-bound-deep-iam-3-policy-size-whitespace-inside-strings-excluded-filled-rejected` | `4df2823` | ported | `Iam/IamBoundDeepIam3PolicySizeWhitespaceInsideStringsExcludedFilledRejected.cs` |
| `iam.iam-bound-deep-iam-3-role-inline-policy-over-10240-significant-chars-rejected` | `4df2823` | ported | `Iam/IamBoundDeepIam3RoleInlinePolicyOver10240SignificantCharsRejected.cs` |
| `iam.iam-bound-deep-iam-3-user-inline-policy-aggregate-over-2048-rejected` | `4df2823` | ported | `Iam/IamBoundDeepIam3UserInlinePolicyAggregateOver2048Rejected.cs` |
| `iam.iam-bound-deep-iam-3-user-inline-policy-over-2048-significant-chars-rejected` | `4df2823` | ported | `Iam/IamBoundDeepIam3UserInlinePolicyOver2048SignificantCharsRejected.cs` |
| `iam.iam-cred-password-policy-violation-and-role-session-change-password-rejected` | `4df2823` | not ported | IAM login profiles and the password policy (not implemented yet) |
| `iam.iam-entity-names-case-insensitive-unique` | `4df2823` | ported | `Iam/IamEntityNamesCaseInsensitiveUnique.cs` |
| `iam.iam-eval-deep-iam-1-date-greater-than-past-instant-allows` | `4df2823` | ported | `Iam/IamEvalDeepIam1DateGreaterThanPastInstantAllows.cs` |
| `iam.iam-eval-deep-iam-1-date-less-than-deadline-passes-then-denied` | `4df2823` | ported | `Iam/IamEvalDeepIam1DateLessThanDeadlinePassesThenDenied.cs` |
| `iam.iam-eval-deep-iam-1-denial-reason-messages-are-distinct` | `4df2823` | ported | `Iam/IamEvalDeepIam1DenialReasonMessagesAreDistinct.cs` |
| `iam.iam-eval-deep-iam-1-omitted-request-tag-operators-diverge-denied` | `4df2823` | ported | `Iam/IamEvalDeepIam1OmittedRequestTagOperatorsDivergeDenied.cs` |
| `iam.iam-eval-deep-iam-1-tag-keys-set-operator-swap-inverts-denied` | `4df2823` | ported | `Iam/IamEvalDeepIam1TagKeysSetOperatorSwapInvertsDenied.cs` |
| `iam.iam-pass-role-to-service` | `4df2823` | not ported | Lambda functions, with IAM roles |
| `iam.iam-simulate-principal-policy` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.inactive-access-key-is-refused-while-its-active-twin-succeeds` | `4df2823` | ported | `Iam/InactiveAccessKeyIsRefusedWhileItsActiveTwinSucceeds.cs` |
| `iam.inactive-ssh-public-key-still-refuses-a-duplicate-upload` | `8105249` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.inline-policy-put-preserves-document-bytes-and-rejects-malformed-shapes` | `4df2823` | ported | `Iam/InlinePolicyPutPreservesDocumentBytesAndRejectsMalformedShapes.cs` |
| `iam.instance-profile-add-nonexistent-role-rejected` | `5861b92` | ported | `Iam/InstanceProfileAddNonexistentRoleRejected.cs` |
| `iam.instance-profile-carries-its-role-arn-path-and-trust-until-removed` | `4df2823` | ported | `Iam/InstanceProfileCarriesItsRoleArnPathAndTrustUntilRemoved.cs` |
| `iam.instance-profile-delete-with-role-conflict-rejected` | `4df2823` | ported | `Iam/InstanceProfileDeleteWithRoleConflictRejected.cs` |
| `iam.instance-profile-re-adding-its-own-role-rejected` | `5861b92` | ported | `Iam/InstanceProfileReAddingItsOwnRoleRejected.cs` |
| `iam.instance-profile-single-role-constraint` | `4df2823` | ported | `Iam/InstanceProfileSingleRoleConstraint.cs` |
| `iam.instance-profile-tag-lifecycle` | `4df2823` | ported | `Iam/InstanceProfileTagLifecycle.cs` |
| `iam.instance-profile-tags-lifecycle` | `4df2823` | ported | `Iam/InstanceProfileTagsLifecycle.cs` |
| `iam.invalid-mfa-authentication-code-rejected` | `4df2823` | not ported | IAM MFA devices (not implemented yet) |
| `iam.invalid-policy-arn-on-attach-detach-rejected` | `4df2823` | ported | `Iam/InvalidPolicyArnOnAttachDetachRejected.cs` |
| `iam.lambda-execution-managed-policies-resolve-by-form` | `5861b92` | ported | `Iam/LambdaExecutionManagedPoliciesResolveByForm.cs` |
| `iam.last-accessed-job-id-read-by-another-principal-rejected` | `8105249` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.last-accessed-job-reads-the-same-through-both-report-readers` | `8105249` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.last-accessed-report-for-instance-profile-arn-rejected` | `8105249` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.last-accessed-report-refused-once-group-deleted` | `f50b34c` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.limit-exceeded-on-add-and-attach-operations` | `4df2823` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.list-account-aliases-contract` | `4df2823` | not ported | IAM account aliases and settings (not implemented yet) |
| `iam.list-attached-role-policies-denied-without-permission` | `4df2823` | ported | `Iam/ListAttachedRolePoliciesDeniedWithoutPermission.cs` |
| `iam.list-attached-role-policies-returns-the-attached-lambda-managed-policies` | `5861b92` | ported | `Iam/ListAttachedRolePoliciesReturnsTheAttachedLambdaManagedPolicies.cs` |
| `iam.list-aws-managed-policies-includes-well-known-policies` | `4df2823` | ported | `Iam/ListAwsManagedPoliciesIncludesWellKnownPolicies.cs` |
| `iam.list-entities-for-policy-usage-and-entity-filters-isolate-matches` | `abd0811` | ported | `Iam/ListEntitiesForPolicyUsageAndEntityFiltersIsolateMatches.cs` |
| `iam.list-group-policies-pages-concatenate-to-unpaged-list` | `f50b34c` | ported | `Iam/ListGroupPoliciesPagesConcatenateToUnpagedList.cs` |
| `iam.list-group-policies-unissued-marker-rejected` | `f50b34c` | ported | `Iam/ListGroupPoliciesUnissuedMarkerRejected.cs` |
| `iam.list-groups-entry-agrees-with-get-group-across-rename-and-move` | `f50b34c` | ported | `Iam/ListGroupsEntryAgreesWithGetGroupAcrossRenameAndMove.cs` |
| `iam.list-groups-granted-on-one-group-arn-denied` | `8105249` | ported | `Iam/ListGroupsGrantedOnOneGroupArnDenied.cs` |
| `iam.list-groups-includes-created` | `4df2823` | ported | `Iam/ListGroupsIncludesCreated.cs` |
| `iam.list-instance-profile-tags-pagination-continuation` | `abd0811` | ported | `Iam/ListInstanceProfileTagsPaginationContinuation.cs` |
| `iam.list-instance-profiles-entry-agrees-with-get-instance-profile-but-omits-tags` | `f50b34c` | ported | `Iam/ListInstanceProfilesEntryAgreesWithGetInstanceProfileButOmitsTags.cs` |
| `iam.list-instance-profiles-for-role` | `4df2823` | ported | `Iam/ListInstanceProfilesForRole.cs` |
| `iam.list-mfa-devices-marker-pages-each-device-once` | `763441b` | not ported | IAM MFA devices (not implemented yet) |
| `iam.list-mfa-devices-unissued-marker-rejected` | `763441b` | not ported | IAM MFA devices (not implemented yet) |
| `iam.list-organizations-features` | `4df2823` | not ported | AWS Organizations features and AssumeRoot (not implemented yet) |
| `iam.list-policies-granting-service-access` | `4df2823` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.list-policies-includes-created` | `4df2823` | ported | `Iam/ListPoliciesIncludesCreated.cs` |
| `iam.list-policies-item-agrees-with-get-policy` | `f50b34c` | ported | `Iam/ListPoliciesItemAgreesWithGetPolicy.cs` |
| `iam.list-policies-only-attached-excludes-unattached-customer-policy` | `abd0811` | ported | `Iam/ListPoliciesOnlyAttachedExcludesUnattachedCustomerPolicy.cs` |
| `iam.list-policy-versions-entries-agree-with-get-policy-version-as-default-moves` | `f50b34c` | ported | `Iam/ListPolicyVersionsEntriesAgreeWithGetPolicyVersionAsDefaultMoves.cs` |
| `iam.list-role-inline-policies` | `4df2823` | ported | `Iam/ListRoleInlinePolicies.cs` |
| `iam.list-roles-by-path-prefix` | `4df2823` | ported | `Iam/ListRolesByPathPrefix.cs` |
| `iam.list-roles-includes-created` | `4df2823` | ported | `Iam/ListRolesIncludesCreated.cs` |
| `iam.list-roles-item-agrees-with-get-role` | `f50b34c` | ported | `Iam/ListRolesItemAgreesWithGetRole.cs` |
| `iam.list-roles-item-agrees-with-get-role-member-by-member` | `f50b34c` | ported | `Iam/ListRolesItemAgreesWithGetRoleMemberByMember.cs` |
| `iam.list-saml-provider-tags-nonexistent-arn-rejected` | `abd0811` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `iam.list-server-certificate-tags-nonexistent-name-rejected` | `abd0811` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.list-server-certificates-path-scoped-marker-walk` | `763441b` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.list-service-specific-credentials-unsupported-service-name-filter-rejected` | `abd0811` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.list-signing-certificates-max-items-one-marker-walk` | `763441b` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.list-ssh-public-keys-stable-upload-order` | `4df2823` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.list-user-inline-policies` | `4df2823` | ported | `Iam/ListUserInlinePolicies.cs` |
| `iam.list-user-policies-max-items-one-marker-walk` | `763441b` | ported | `Iam/ListUserPoliciesMaxItemsOneMarkerWalk.cs` |
| `iam.list-user-policies-unissued-marker-rejected` | `763441b` | ported | `Iam/ListUserPoliciesUnissuedMarkerRejected.cs` |
| `iam.list-user-tags-max-items-above-range-rejected` | `763441b` | ported | `Iam/ListUserTagsMaxItemsAboveRangeRejected.cs` |
| `iam.list-user-tags-max-items-one-marker-walk` | `763441b` | ported | `Iam/ListUserTagsMaxItemsOneMarkerWalk.cs` |
| `iam.list-users-by-path-prefix` | `4df2823` | ported | `Iam/ListUsersByPathPrefix.cs` |
| `iam.list-users-includes-created` | `4df2823` | ported | `Iam/ListUsersIncludesCreated.cs` |
| `iam.list-users-path-prefix-includes-nested-paths-and-follows-a-repath` | `5861b92` | ported | `Iam/ListUsersPathPrefixIncludesNestedPathsAndFollowsARepath.cs` |
| `iam.list-virtual-mfa-devices-any-status-pages-match-unpaged-list` | `8105249` | not ported | IAM MFA devices (not implemented yet) |
| `iam.list-virtual-mfa-devices-unassigned-marker-walk` | `763441b` | not ported | IAM MFA devices (not implemented yet) |
| `iam.list-virtual-mfa-devices-unissued-marker-rejected` | `8105249` | not ported | IAM MFA devices (not implemented yet) |
| `iam.login-profile-create-race-single-winner` | `4df2823` | not ported | IAM login profiles and the password policy (not implemented yet) |
| `iam.login-profile-lifecycle` | `4df2823` | not ported | IAM login profiles and the password policy (not implemented yet) |
| `iam.malformed-json-policy` | `4df2823` | ported | `Iam/MalformedJsonPolicy.cs` |
| `iam.malformed-policy-document-rejected` | `4df2823` | not ported | IAM login profiles and the password policy (not implemented yet) |
| `iam.mfa-device-delete-while-enabled-rejected` | `4df2823` | not ported | IAM MFA devices (not implemented yet) |
| `iam.mfa-device-full-lifecycle` | `4df2823` | not ported | IAM MFA devices (not implemented yet) |
| `iam.mfa-device-resync-code-window-enforced` | `4df2823` | not ported | IAM MFA devices (not implemented yet) |
| `iam.mfa-device-tag-lifecycle` | `4df2823` | not ported | IAM MFA devices (not implemented yet) |
| `iam.mfa-device-tag-unicode-value-preserved` | `4df2823` | not ported | IAM MFA devices (not implemented yet) |
| `iam.mfa-device-tagging` | `4df2823` | not ported | IAM MFA devices (not implemented yet) |
| `iam.mfa-device-tags-lifecycle` | `4df2823` | not ported | IAM MFA devices (not implemented yet) |
| `iam.mfa-devices-list-order-stable` | `4df2823` | not ported | IAM MFA devices (not implemented yet) |
| `iam.mfa-devices-per-user-quota-exceeded-rejected` | `abd0811` | not ported | IAM MFA devices (not implemented yet) |
| `iam.minted-identifier-prefixes-and-arn-paths` | `4df2823` | ported | `Iam/MintedIdentifierPrefixesAndArnPaths.cs` |
| `iam.non-attachable-policy-boundary-rejected` | `4df2823` | ported | `Iam/NonAttachablePolicyBoundaryRejected.cs` |
| `iam.non-user-caller-must-specify-username-rejected` | `4df2823` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.not-principal-in-a-role-trust-policy` | `5861b92` | ported | `Iam/NotPrincipalInARoleTrustPolicy.cs` |
| `iam.null-condition-on-an-empty-valued-principal-tag-denied` | `8105249` | ported | `Iam/NullConditionOnAnEmptyValuedPrincipalTagDenied.cs` |
| `iam.oidc-context-provider-duplicate-target-key-rejected` | `f50b34c` | not ported | IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) |
| `iam.oidc-context-provider-key-definitions-above-ten-rejected` | `f50b34c` | not ported | IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) |
| `iam.oidc-context-provider-update-replaces-whole-and-remove-clears` | `f50b34c` | not ported | IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) |
| `iam.oidc-context-provider-with-remove-flag-rejected` | `f50b34c` | not ported | IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) |
| `iam.oidc-provider-add-client-id-limit-exceeded-rejected` | `4df2823` | not ported | IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) |
| `iam.oidc-provider-tag-lifecycle` | `4df2823` | not ported | IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) |
| `iam.oidc-provider-tags-lifecycle` | `4df2823` | not ported | IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) |
| `iam.oidc-thumbprint-list-order-round-trip` | `4df2823` | not ported | IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) |
| `iam.op-contract-acceptDelegationRequest` | `4df2823` | not ported | IAM delegation requests (not implemented yet) |
| `iam.op-contract-acquireRole` | `4df2823` | not ported | IAM workload identity (not implemented yet) |
| `iam.op-contract-add-client-id-to-openid-connect-provider` | `4df2823` | not ported | Cognito user or identity pools |
| `iam.op-contract-add-role-to-instance-profile` | `4df2823` | ported | `Iam/OpContractAddRoleToInstanceProfile.cs` |
| `iam.op-contract-add-user-to-group` | `4df2823` | ported | `Iam/OpContractAddUserToGroup.cs` |
| `iam.op-contract-associateDelegationRequest` | `4df2823` | not ported | IAM delegation requests (not implemented yet) |
| `iam.op-contract-attach-group-policy` | `4df2823` | ported | `Iam/OpContractAttachGroupPolicy.cs` |
| `iam.op-contract-attach-role-policy` | `4df2823` | ported | `Iam/OpContractAttachRolePolicy.cs` |
| `iam.op-contract-attach-user-policy` | `4df2823` | ported | `Iam/OpContractAttachUserPolicy.cs` |
| `iam.op-contract-create-access-key` | `4df2823` | ported | `Iam/OpContractCreateAccessKey.cs` |
| `iam.op-contract-create-account-alias` | `4df2823` | not ported | IAM account aliases and settings (not implemented yet) |
| `iam.op-contract-create-group` | `4df2823` | ported | `Iam/OpContractCreateGroup.cs` |
| `iam.op-contract-create-instance-profile` | `4df2823` | ported | `Iam/OpContractCreateInstanceProfile.cs` |
| `iam.op-contract-create-openid-connect-provider` | `4df2823` | not ported | Cognito user or identity pools |
| `iam.op-contract-create-policy` | `4df2823` | ported | `Iam/OpContractCreatePolicy.cs` |
| `iam.op-contract-create-policy-version` | `4df2823` | ported | `Iam/OpContractCreatePolicyVersion.cs` |
| `iam.op-contract-create-role` | `4df2823` | ported | `Iam/OpContractCreateRole.cs` |
| `iam.op-contract-create-user` | `4df2823` | ported | `Iam/OpContractCreateUser.cs` |
| `iam.op-contract-createServiceSpecificCredential` | `4df2823` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.op-contract-deleteAccessKey` | `4df2823` | ported | `Iam/OpContractDeleteAccessKey.cs` |
| `iam.op-contract-deleteAccountAlias` | `4df2823` | not ported | IAM account aliases and settings (not implemented yet) |
| `iam.op-contract-deleteGroup` | `4df2823` | ported | `Iam/OpContractDeleteGroup.cs` |
| `iam.op-contract-deleteGroupPolicy` | `4df2823` | ported | `Iam/OpContractDeleteGroupPolicy.cs` |
| `iam.op-contract-deleteInstanceProfile` | `4df2823` | ported | `Iam/OpContractDeleteInstanceProfile.cs` |
| `iam.op-contract-deleteOpenIDConnectProvider` | `4df2823` | not ported | IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) |
| `iam.op-contract-deletePolicy` | `4df2823` | ported | `Iam/OpContractDeletePolicy.cs` |
| `iam.op-contract-deletePolicyVersion` | `4df2823` | ported | `Iam/OpContractDeletePolicyVersion.cs` |
| `iam.op-contract-deleteRole` | `4df2823` | ported | `Iam/OpContractDeleteRole.cs` |
| `iam.op-contract-deleteRolePermissionsBoundary` | `4df2823` | ported | `Iam/OpContractDeleteRolePermissionsBoundary.cs` |
| `iam.op-contract-deleteRolePolicy` | `4df2823` | ported | `Iam/OpContractDeleteRolePolicy.cs` |
| `iam.op-contract-deleteServiceSpecificCredential` | `4df2823` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.op-contract-deleteUser` | `4df2823` | ported | `Iam/OpContractDeleteUser.cs` |
| `iam.op-contract-deleteUserPermissionsBoundary` | `4df2823` | ported | `Iam/OpContractDeleteUserPermissionsBoundary.cs` |
| `iam.op-contract-deleteUserPolicy` | `4df2823` | ported | `Iam/OpContractDeleteUserPolicy.cs` |
| `iam.op-contract-detachGroupPolicy` | `4df2823` | ported | `Iam/OpContractDetachGroupPolicy.cs` |
| `iam.op-contract-detachRolePolicy` | `4df2823` | ported | `Iam/OpContractDetachRolePolicy.cs` |
| `iam.op-contract-detachUserPolicy` | `4df2823` | ported | `Iam/OpContractDetachUserPolicy.cs` |
| `iam.op-contract-disableOutboundWebIdentityFederation` | `4df2823` | not ported | IAM outbound web identity federation (not implemented yet) |
| `iam.op-contract-enableOutboundWebIdentityFederation` | `4df2823` | not ported | IAM outbound web identity federation (not implemented yet) |
| `iam.op-contract-generateCredentialReport` | `4df2823` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.op-contract-generateOrganizationsAccessReport` | `4df2823` | not ported | AWS Organizations features and AssumeRoot (not implemented yet) |
| `iam.op-contract-generateServiceLastAccessedDetails` | `4df2823` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.op-contract-getAccessKeyLastUsed` | `4df2823` | ported | `Iam/OpContractGetAccessKeyLastUsed.cs` |
| `iam.op-contract-getAccountAuthorizationDetails` | `4df2823` | ported | `Iam/OpContractGetAccountAuthorizationDetails.cs` |
| `iam.op-contract-getAccountProperties` | `4df2823` | not ported | IAM account aliases and settings (not implemented yet) |
| `iam.op-contract-getAccountSummary` | `4df2823` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.op-contract-getContextKeysForCustomPolicy` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.op-contract-getContextKeysForPrincipalPolicy` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.op-contract-getCredentialReport` | `4df2823` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.op-contract-getDelegationRequest` | `4df2823` | not ported | IAM delegation requests (not implemented yet) |
| `iam.op-contract-getGroup` | `4df2823` | ported | `Iam/OpContractGetGroup.cs` |
| `iam.op-contract-getGroupPolicy` | `4df2823` | ported | `Iam/OpContractGetGroupPolicy.cs` |
| `iam.op-contract-getPolicy` | `4df2823` | ported | `Iam/OpContractGetPolicy.cs` |
| `iam.op-contract-getPolicyVersion` | `4df2823` | ported | `Iam/OpContractGetPolicyVersion.cs` |
| `iam.op-contract-list-attached-role-policies-multi-attach-detach` | `4df2823` | ported | `Iam/OpContractListAttachedRolePoliciesMultiAttachDetach.cs` |
| `iam.op-contract-list-attached-user-policies-multi-attach-detach` | `4df2823` | ported | `Iam/OpContractListAttachedUserPoliciesMultiAttachDetach.cs` |
| `iam.op-contract-list-groups` | `4df2823` | ported | `Iam/OpContractListGroups.cs` |
| `iam.op-contract-list-instance-profiles` | `4df2823` | ported | `Iam/OpContractListInstanceProfiles.cs` |
| `iam.op-contract-list-instance-profiles-for-role` | `4df2823` | ported | `Iam/OpContractListInstanceProfilesForRole.cs` |
| `iam.op-contract-list-open-id-connect-providers` | `4df2823` | not ported | IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) |
| `iam.op-contract-list-organizations-features` | `4df2823` | not ported | AWS Organizations features and AssumeRoot (not implemented yet) |
| `iam.op-contract-list-policies` | `4df2823` | ported | `Iam/OpContractListPolicies.cs` |
| `iam.op-contract-list-policies-granting-service-access` | `4df2823` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.op-contract-list-policy-versions` | `4df2823` | ported | `Iam/OpContractListPolicyVersions.cs` |
| `iam.op-contract-list-roles` | `4df2823` | ported | `Iam/OpContractListRoles.cs` |
| `iam.op-contract-list-users` | `4df2823` | ported | `Iam/ListUsersPaginationAndPathFilter.cs` |
| `iam.op-contract-list-users-live-enforcement-denied` | `abd0811` | ported | `Iam/OpContractListUsersLiveEnforcementDenied.cs` |
| `iam.op-contract-listAccessKeys` | `4df2823` | ported | `Iam/OpContractListAccessKeys.cs` |
| `iam.op-contract-listAttachedGroupPolicies` | `4df2823` | ported | `Iam/OpContractListAttachedGroupPolicies.cs` |
| `iam.op-contract-listEntitiesForPolicy-role-and-user` | `4df2823` | ported | `Iam/OpContractListEntitiesForPolicyRoleAndUser.cs` |
| `iam.op-contract-listGroups-missing-permission-denied` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.op-contract-listGroups-path-prefix` | `4df2823` | ported | `Iam/OpContractListGroupsPathPrefix.cs` |
| `iam.op-contract-listGroupsForUser-two-groups` | `4df2823` | ported | `Iam/OpContractListGroupsForUserTwoGroups.cs` |
| `iam.op-contract-listInstanceProfiles-missing-permission-denied` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.op-contract-listInstanceProfiles-path-prefix` | `4df2823` | ported | `Iam/OpContractListInstanceProfilesPathPrefix.cs` |
| `iam.op-contract-listOpenIDConnectProviders-explicit-deny-rejected` | `4df2823` | not ported | IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) |
| `iam.op-contract-listOpenIDConnectProviders-membership` | `4df2823` | not ported | IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) |
| `iam.op-contract-listPolicies-pagination` | `4df2823` | ported | `Iam/OpContractListPoliciesPagination.cs` |
| `iam.op-contract-listPolicies-path-prefix` | `4df2823` | ported | `Iam/OpContractListPoliciesPathPrefix.cs` |
| `iam.op-contract-listRolePolicies-single-inline` | `4df2823` | ported | `Iam/OpContractListRolePoliciesSingleInline.cs` |
| `iam.op-contract-listRoleTags-exact-set` | `4df2823` | ported | `Iam/OpContractListRoleTagsExactSet.cs` |
| `iam.op-contract-listRoles-missing-permission-denied` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.op-contract-listUserPolicies-single-inline` | `4df2823` | ported | `Iam/OpContractListUserPoliciesSingleInline.cs` |
| `iam.op-contract-listUserTags-exact-set` | `4df2823` | ported | `Iam/OpContractListUserTagsExactSet.cs` |
| `iam.op-contract-listUsers-missing-permission-denied` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.op-contract-listUsers-path-prefix` | `4df2823` | ported | `Iam/OpContractListUsersPathPrefix.cs` |
| `iam.op-contract-put-account-properties` | `4df2823` | not ported | IAM account aliases and settings (not implemented yet) |
| `iam.op-contract-put-role-policy` | `4df2823` | ported | `Iam/OpContractPutRolePolicy.cs` |
| `iam.op-contract-put-user-policy` | `4df2823` | ported | `Iam/OpContractPutUserPolicy.cs` |
| `iam.op-contract-remove-client-id-from-oidc-provider` | `4df2823` | not ported | Cognito user or identity pools |
| `iam.op-contract-remove-client-id-from-open-id-connect-provider` | `4df2823` | not ported | IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) |
| `iam.op-contract-remove-role-from-instance-profile` | `4df2823` | ported | `Iam/OpContractRemoveRoleFromInstanceProfile.cs` |
| `iam.op-contract-remove-user-from-group` | `4df2823` | ported | `Iam/OpContractRemoveUserFromGroup.cs` |
| `iam.op-contract-resync-mfa-device` | `4df2823` | not ported | IAM MFA devices (not implemented yet) |
| `iam.op-contract-set-security-token-service-preferences` | `4df2823` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.op-contract-simulate-custom-policy` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.op-contract-simulate-principal-policy` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.op-contract-tag-role` | `4df2823` | ported | `Iam/OpContractTagRole.cs` |
| `iam.op-contract-tag-user` | `4df2823` | ported | `Iam/OpContractTagUser.cs` |
| `iam.op-contract-untag-role` | `4df2823` | ported | `Iam/OpContractUntagRole.cs` |
| `iam.op-contract-untag-user` | `4df2823` | ported | `Iam/OpContractUntagUser.cs` |
| `iam.op-contract-updateAccessKey` | `4df2823` | ported | `Iam/OpContractUpdateAccessKey.cs` |
| `iam.op-contract-updateAssumeRolePolicy` | `4df2823` | ported | `Iam/OpContractUpdateAssumeRolePolicy.cs` |
| `iam.op-contract-updateOpenIDConnectProviderThumbprint` | `4df2823` | not ported | IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) |
| `iam.outbound-web-identity-federation-toggle` | `4df2823` | not ported | IAM outbound web identity federation (not implemented yet) |
| `iam.pass-role-passed-to-service-condition-on-create-function` | `5861b92` | not ported | Lambda functions, with IAM roles |
| `iam.percent-escape-in-policy-value-kept-and-in-policy-name-rejected` | `4df2823` | ported | `Iam/PercentEscapeInPolicyValueKeptAndInPolicyNameRejected.cs` |
| `iam.permissions-boundary-alone-never-grants-a-real-signed-call` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.permissions-boundary-caps-a-real-signed-call` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.permissions-boundary-condition-key-gates-a-delegated-create-user` | `abd0811` | ported | `Iam/PermissionsBoundaryConditionKeyGatesADelegatedCreateUser.cs` |
| `iam.permissions-boundary-lifecycle` | `4df2823` | ported | `Iam/PermissionsBoundaryLifecycle.cs` |
| `iam.permissions-boundary-non-attachable-policy-rejected` | `4df2823` | ported | `Iam/PermissionsBoundaryNonAttachablePolicyRejected.cs` |
| `iam.policies-granting-service-access-follow-live-attachments` | `8105249` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.policies-granting-service-access-follows-live-policies-not-the-report` | `8105249` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.policy-arn-condition-scopes-delegated-attach-other-policy-denied` | `abd0811` | ported | `Iam/PolicyArnConditionScopesDelegatedAttachOtherPolicyDenied.cs` |
| `iam.policy-documents-are-url-encoded-on-the-query-wire` | `4df2823` | ported | `Iam/PolicyDocumentsAreUrlEncodedOnTheQueryWire.cs` |
| `iam.policy-empty-statement-array` | `4df2823` | ported | `Iam/PolicyEmptyStatementArray.cs` |
| `iam.policy-invalid-effect` | `4df2823` | ported | `Iam/PolicyInvalidEffect.cs` |
| `iam.policy-missing-action` | `4df2823` | ported | `Iam/PolicyMissingAction.cs` |
| `iam.policy-missing-statement` | `4df2823` | ported | `Iam/PolicyMissingStatement.cs` |
| `iam.policy-report-entities-carry-each-identity-path-and-id` | `8105249` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.policy-service-access-report-follows-the-default-version` | `8105249` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.policy-simulation-explicit-deny-overrides-allow` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.policy-tag-lifecycle` | `4df2823` | ported | `Iam/PolicyTagLifecycle.cs` |
| `iam.policy-tags-lifecycle` | `4df2823` | ported | `Iam/PolicyTagsLifecycle.cs` |
| `iam.policy-variable-username-scopes-one-shared-policy-per-caller` | `4df2823` | ported | `Iam/PolicyVariableUsernameScopesOneSharedPolicyPerCaller.cs` |
| `iam.policy-version-delete-default-rejected` | `4df2823` | ported | `Iam/PolicyVersionDeleteDefaultRejected.cs` |
| `iam.policy-version-ids-are-not-reused-after-deletes-at-the-version-limit` | `f50b34c` | ported | `Iam/PolicyVersionIdsAreNotReusedAfterDeletesAtTheVersionLimit.cs` |
| `iam.policy-version-limit` | `4df2823` | ported | `Iam/PolicyVersionLimit.cs` |
| `iam.policy-version-limit-exceeded` | `4df2823` | ported | `Iam/PolicyVersionLimitExceeded.cs` |
| `iam.policy-versions-create-and-list` | `4df2823` | ported | `Iam/PolicyVersionsCreateAndList.cs` |
| `iam.principal-arn-of-a-role-under-a-path-in-trust-and-resource-conditions` | `5861b92` | ported | `Iam/PrincipalArnOfARoleUnderAPathInTrustAndResourceConditions.cs` |
| `iam.principal-tag-condition-matches-a-256-character-non-ascii-user-tag` | `f50b34c` | ported | `Iam/PrincipalTagConditionMatchesA256CharacterNonAsciiUserTag.cs` |
| `iam.put-account-properties` | `4df2823` | not ported | IAM account aliases and settings (not implemented yet) |
| `iam.put-get-role-inline-policy` | `4df2823` | ported | `Iam/PutGetRoleInlinePolicy.cs` |
| `iam.put-get-user-inline-policy` | `4df2823` | ported | `Iam/PutGetUserInlinePolicy.cs` |
| `iam.put-group-policy-members-read-back-as-given-with-punctuated-name-and-latin1-text` | `f50b34c` | ported | `Iam/PutGroupPolicyMembersReadBackAsGivenWithPunctuatedNameAndLatin1Text.cs` |
| `iam.put-group-policy-nonexistent-group-rejected` | `abd0811` | ported | `Iam/PutGroupPolicyNonexistentGroupRejected.cs` |
| `iam.put-group-policy-overwrite-replaces-the-prior-document` | `abd0811` | ported | `Iam/PutGroupPolicyOverwriteReplacesThePriorDocument.cs` |
| `iam.put-group-policy-with-principal-element-rejected` | `f50b34c` | ported | `Iam/PutGroupPolicyWithPrincipalElementRejected.cs` |
| `iam.put-role-permissions-boundary-non-attachable-rejected` | `4df2823` | ported | `Iam/PutRolePermissionsBoundaryNonAttachableRejected.cs` |
| `iam.put-role-permissions-boundary-overwrite-replaces-previous-boundary` | `abd0811` | ported | `Iam/PutRolePermissionsBoundaryOverwriteReplacesPreviousBoundary.cs` |
| `iam.put-role-permissions-boundary-with-service-role-policy-rejected` | `4df2823` | ported | `Iam/PutRolePermissionsBoundaryWithServiceRolePolicyRejected.cs` |
| `iam.put-user-permissions-boundary-non-attachable-rejected` | `4df2823` | ported | `Iam/PutUserPermissionsBoundaryNonAttachableRejected.cs` |
| `iam.reject-delete-role-still-in-instance-profile` | `4df2823` | ported | `Iam/RejectDeleteRoleStillInInstanceProfile.cs` |
| `iam.reject-identity-policy-containing-principal` | `4df2823` | ported | `Iam/RejectIdentityPolicyContainingPrincipal.cs` |
| `iam.reject-trust-policy-without-principal` | `4df2823` | ported | `Iam/RejectTrustPolicyWithoutPrincipal.cs` |
| `iam.remove-client-id-not-associated-idempotent-noop` | `4df2823` | not ported | IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) |
| `iam.remove-role-from-instance-profile` | `4df2823` | ported | `Iam/RemoveRoleFromInstanceProfile.cs` |
| `iam.requested-region-for-global-iam-is-us-east-1-other-region-denied` | `4df2823` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.resource-level-arn-scoping-enforced-on-a-real-call` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.resource-tag-condition-on-a-256-character-value-rejects-a-last-character-mismatch` | `f50b34c` | ported | `Iam/ResourceTagConditionOnA256CharacterValueRejectsALastCharacterMismatch.cs` |
| `iam.resync-mfa-device-invalid-code-rejected` | `4df2823` | not ported | IAM MFA devices (not implemented yet) |
| `iam.role-access-report-ignores-boundary-and-trust-policy` | `8105249` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.role-arn-format` | `4df2823` | ported | `Iam/RoleArnFormat.cs` |
| `iam.role-arn-passed-as-role-name-rejected` | `f50b34c` | ported | `Iam/RoleArnPassedAsRoleNameRejected.cs` |
| `iam.role-delete-with-attached-policy-rejected` | `4df2823` | ported | `Iam/RoleDeleteWithAttachedPolicyRejected.cs` |
| `iam.role-in-two-instance-profiles-delete-rejected-until-removed-from-both` | `5861b92` | ported | `Iam/RoleInTwoInstanceProfilesDeleteRejectedUntilRemovedFromBoth.cs` |
| `iam.role-last-accessed-report-lists-only-that-role-beside-policy-report` | `f50b34c` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.role-lifecycle-crud` | `4df2823` | ported | `Iam/RoleLifecycleCrud.cs` |
| `iam.role-max-session-duration-survives-description-updates-and-caps-assume-role-rejected` | `f50b34c` | ported | `Iam/RoleMaxSessionDurationSurvivesDescriptionUpdatesAndCapsAssumeRoleRejected.cs` |
| `iam.role-permissions-boundary-invalid-arn-rejected` | `4df2823` | ported | `Iam/RolePermissionsBoundaryInvalidArnRejected.cs` |
| `iam.role-permissions-boundary-lifecycle` | `4df2823` | ported | `Iam/RolePermissionsBoundaryLifecycle.cs` |
| `iam.role-session-duration-and-description-bounds-rejected` | `4df2823` | ported | `Iam/RoleSessionDurationAndDescriptionBoundsRejected.cs` |
| `iam.role-with-path` | `4df2823` | ported | `Iam/RoleWithPath.cs` |
| `iam.root-path-aws-managed-policies-attach-to-role` | `f50b34c` | ported | `Iam/RootPathAwsManagedPoliciesAttachToRole.cs` |
| `iam.saml-metadata-document-byte-round-trip` | `4df2823` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `iam.saml-provider-assertion-encryption-required-without-a-key-rejected` | `abd0811` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `iam.saml-provider-identity-providers-quota-exceeded-rejected` | `abd0811` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `iam.saml-provider-invalid-metadata-document-rejected` | `4df2823` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `iam.saml-provider-keys-quota-exceeded-rejected` | `abd0811` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `iam.saml-provider-lifecycle` | `4df2823` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `iam.saml-provider-tag-lifecycle` | `4df2823` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `iam.saml-provider-tagging` | `4df2823` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `iam.sep-policy-composition-action-wildcards-match-exactly-the-documented-set-denied-outside` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.sep-policy-composition-allow-notaction-grants-complement-on-named-resource-only-denied-elsewhere` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.sep-policy-composition-boundary-caps-identity-allow-denied-by-simulator-and-real-call` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.sep-policy-composition-group-managed-deny-overrides-user-allows-denied-by-simulator-and-real-call` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.sep-policy-composition-managed-grant-eventually-applies-and-revocation-eventually-denied` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.sep-policy-composition-principal-tag-condition-simulated-with-real-tags-denied-on-mismatch` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.sep-policy-composition-request-and-resource-tag-conditions-and-together-denied-when-either-fails` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.sep-policy-composition-securetransport-condition-denied-when-policy-requires-plaintext` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.sep-policy-composition-session-policy-narrows-never-widens-denied-by-simulator-and-real-call` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.sep-policy-composition-sourceip-condition-gates-real-call-denied-outside-cidr` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.sep-policy-composition-stringnotequals-missing-sourcevpce-key-deny-applies-denied-by-simulator-and-real-call` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.server-certificate-body-chain-and-key-match` | `4df2823` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.server-certificate-body-outside-latin1-rejected` | `8105249` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.server-certificate-chain-out-of-range-character-rejected` | `8105249` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.server-certificate-lifecycle` | `4df2823` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.server-certificate-tag-lifecycle` | `4df2823` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.server-certificate-tagging` | `4df2823` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.service-last-accessed-details-generation-lifecycle` | `4df2823` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.service-last-accessed-report-lists-only-services-the-users-policies-allow` | `f50b34c` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.service-linked-role-attach-policy-rejected` | `4df2823` | not ported | IAM service-linked roles (not implemented yet) |
| `iam.service-linked-role-create-delete` | `4df2823` | not ported | IAM service-linked roles (not implemented yet) |
| `iam.service-linked-role-immutability-rejected` | `4df2823` | not ported | IAM service-linked roles (not implemented yet) |
| `iam.service-linked-role-inline-policy-attach-rejected` | `4df2823` | not ported | IAM service-linked roles (not implemented yet) |
| `iam.service-linked-role-lifecycle` | `4df2823` | not ported | IAM service-linked roles (not implemented yet) |
| `iam.service-linked-role-trust-policy-immutable-rejected` | `4df2823` | not ported | IAM service-linked roles (not implemented yet) |
| `iam.service-linked-role-unmodifiable-enforced` | `4df2823` | not ported | IAM service-linked roles (not implemented yet) |
| `iam.service-linked-role-with-a-taken-custom-suffix-rejected` | `f50b34c` | not ported | IAM service-linked roles (not implemented yet) |
| `iam.service-role-at-root-path-reads-back-multi-statement-trust-and-two-attachments` | `4df2823` | ported | `Iam/ServiceRoleAtRootPathReadsBackMultiStatementTrustAndTwoAttachments.cs` |
| `iam.service-specific-credential-create-length-and-age-bounds-rejected` | `763441b` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.service-specific-credential-cross-user-isolation-rejected` | `4df2823` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.service-specific-credential-lifecycle` | `4df2823` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.service-specific-credential-long-term-api-key-shape` | `4df2823` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.service-specific-credential-quota-race` | `4df2823` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.service-specific-credential-unsupported-service-rejected` | `4df2823` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.session-of-a-deleted-role-against-resource-policies` | `5861b92` | ported | `Iam/SessionOfADeletedRoleAgainstResourcePolicies.cs` |
| `iam.session-policy-intersects-the-role-policy` | `4df2823` | ported | `Iam/SessionPolicyIntersectsTheRolePolicy.cs` |
| `iam.session-token-of-a-deleted-user-against-resource-policies` | `5861b92` | ported | `Iam/SessionTokenOfADeletedUserAgainstResourcePolicies.cs` |
| `iam.set-default-policy-version-invalid-version-rejected` | `4df2823` | ported | `Iam/SetDefaultPolicyVersionInvalidVersionRejected.cs` |
| `iam.set-default-policy-version-lifecycle` | `4df2823` | ported | `Iam/SetDefaultPolicyVersionLifecycle.cs` |
| `iam.set-security-token-service-preferences` | `4df2823` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.signing-certificate-duplicate-rejected` | `4df2823` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.signing-certificate-id-off-pattern-rejected` | `8105249` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.signing-certificate-lifecycle` | `4df2823` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.simulate-allow-agrees-with-a-real-signed-call` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.simulate-condition-key-context-entries` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.simulate-custom-policy` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.simulate-custom-policy-permissions-boundary-intersection` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.simulate-custom-policy-uses-context-keys` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.simulate-explicit-deny-overrides-allow` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.simulate-invalid-input-rejected` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.simulate-notaction-and-wildcard-matching` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.simulate-principal-policy-attached-boundary-caps-allow` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.simulate-principal-policy-group-inherited-permission` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam.ssh-public-key-body-encoding-round-trip` | `4df2823` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.ssh-public-key-duplicate-is-judged-by-key-material-per-user` | `8105249` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.ssh-public-key-duplicate-rejected` | `4df2823` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.ssh-public-key-duplicate-upload-rejected` | `4df2823` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.ssh-public-key-fingerprint-consistent-across-encodings` | `4df2823` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.ssh-public-key-lifecycle` | `4df2823` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.ssh-public-key-server-computed-fingerprint-matches-key` | `4df2823` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.sts-preferences-update-persists` | `4df2823` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.tag-aws-managed-policy-rejected` | `abd0811` | ported | `Iam/TagAwsManagedPolicyRejected.cs` |
| `iam.tag-instance-profile` | `4df2823` | ported | `Iam/TagInstanceProfile.cs` |
| `iam.tag-instance-profile-duplicate-key-rejected` | `abd0811` | ported | `Iam/TagInstanceProfileDuplicateKeyRejected.cs` |
| `iam.tag-instance-profile-reserved-prefix-rejected` | `4df2823` | ported | `Iam/TagInstanceProfileReservedPrefixRejected.cs` |
| `iam.tag-mfa-device-reserved-prefix-rejected` | `abd0811` | not ported | IAM MFA devices (not implemented yet) |
| `iam.tag-mfadevice` | `4df2823` | not ported | IAM MFA devices (not implemented yet) |
| `iam.tag-nonexistent-mfa-device-rejected-not-silently-accepted` | `4df2823` | not ported | IAM MFA devices (not implemented yet) |
| `iam.tag-open-id-connect-provider-reserved-prefix-rejected` | `abd0811` | not ported | Cognito user or identity pools |
| `iam.tag-open-idconnect-provider` | `4df2823` | not ported | IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) |
| `iam.tag-policy` | `4df2823` | ported | `Iam/TagPolicy.cs` |
| `iam.tag-policy-duplicate-key-rejected` | `abd0811` | ported | `Iam/TagPolicyDuplicateKeyRejected.cs` |
| `iam.tag-policy-exceeds-limit-rejected` | `4df2823` | ported | `Iam/TagPolicyExceedsLimitRejected.cs` |
| `iam.tag-policy-reserved-prefix-rejected` | `abd0811` | ported | `Iam/TagPolicyReservedPrefixRejected.cs` |
| `iam.tag-role` | `4df2823` | ported | `Iam/TagRole.cs` |
| `iam.tag-samlprovider` | `4df2823` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `iam.tag-server-certificate` | `4df2823` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.tag-user` | `4df2823` | ported | `Iam/TagUser.cs` |
| `iam.tag-user-fifty-tag-cap-overwrite-does-not-consume-it` | `abd0811` | ported | `Iam/TagUserFiftyTagCapOverwriteDoesNotConsumeIt.cs` |
| `iam.tag-user-reserved-prefix-rejected` | `abd0811` | ported | `Iam/TagUserReservedPrefixRejected.cs` |
| `iam.team-role-absent-inline-policy-no-such-entity` | `5861b92` | ported | `Iam/TeamRoleAbsentInlinePolicyNoSuchEntity.cs` |
| `iam.team-role-delete-with-inline-policies-conflict` | `5861b92` | ported | `Iam/TeamRoleDeleteWithInlinePoliciesConflict.cs` |
| `iam.team-role-deny-simulates-reads-explicit-delivery-implicit` | `5861b92` | not ported | IAM policy simulator (not implemented yet) |
| `iam.team-role-logs-read-policy-round-trips` | `5861b92` | ported | `Iam/TeamRoleLogsReadPolicyRoundTrips.cs` |
| `iam.team-role-policy-custom-simulation-agrees-with-principal` | `5861b92` | not ported | IAM policy simulator (not implemented yet) |
| `iam.third-access-key-for-profile-user-rejected-limit-exceeded` | `5861b92` | ported | `Iam/ThirdAccessKeyForProfileUserRejectedLimitExceeded.cs` |
| `iam.trust-policy-denies-assume-role-for-an-unnamed-principal` | `4df2823` | ported | `Iam/TrustPolicyDeniesAssumeRoleForAnUnnamedPrincipal.cs` |
| `iam.trust-policy-principal-of-deleted-role-reads-back-as-unique-id` | `5861b92` | ported | `Iam/TrustPolicyPrincipalOfDeletedRoleReadsBackAsUniqueId.cs` |
| `iam.trust-policy-validation` | `4df2823` | ported | `Iam/TrustPolicyValidation.cs` |
| `iam.unqualified-operator-on-multivalued-key-never-matches` | `5861b92` | ported | `Iam/UnqualifiedOperatorOnMultivaluedKeyNeverMatches.cs` |
| `iam.unrecognized-ssh-public-key-encoding-rejected` | `4df2823` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.unsupported-service-specific-credential-rejected` | `4df2823` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.untag-instance-profile` | `4df2823` | ported | `Iam/UntagInstanceProfile.cs` |
| `iam.untag-mfadevice` | `4df2823` | not ported | IAM MFA devices (not implemented yet) |
| `iam.untag-nonexistent-mfa-device-returns-nosuchentity` | `4df2823` | not ported | IAM MFA devices (not implemented yet) |
| `iam.untag-open-idconnect-provider` | `4df2823` | not ported | IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) |
| `iam.untag-policy` | `4df2823` | known gap: Other | `Iam/UntagPolicy.cs` |
| `iam.untag-role` | `4df2823` | ported | `Iam/UntagRole.cs` |
| `iam.untag-samlprovider` | `4df2823` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `iam.untag-server-certificate` | `4df2823` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.untag-user` | `4df2823` | ported | `Iam/UntagUser.cs` |
| `iam.update-assume-role-policy` | `4df2823` | ported | `Iam/UpdateAssumeRolePolicy.cs` |
| `iam.update-group-name` | `4df2823` | ported | `Iam/UpdateGroupName.cs` |
| `iam.update-group-name-conflict-rejected` | `4df2823` | ported | `Iam/UpdateGroupNameConflictRejected.cs` |
| `iam.update-group-new-path-malformed-rejected` | `abd0811` | ported | `Iam/UpdateGroupNewPathMalformedRejected.cs` |
| `iam.update-group-rename` | `4df2823` | ported | `Iam/UpdateGroupRename.cs` |
| `iam.update-group-rename-conflict-rejected` | `4df2823` | ported | `Iam/UpdateGroupRenameConflictRejected.cs` |
| `iam.update-login-profile-password-over-128-chars-rejected` | `8105249` | not ported | IAM login profiles and the password policy (not implemented yet) |
| `iam.update-password-policy-length-above-max-rejected` | `abd0811` | not ported | IAM login profiles and the password policy (not implemented yet) |
| `iam.update-role-description-and-metadata` | `4df2823` | ported | `Iam/UpdateRoleDescriptionAndMetadata.cs` |
| `iam.update-role-metadata` | `4df2823` | ported | `Iam/UpdateRoleMetadata.cs` |
| `iam.update-role-signin-duration-with-reset-in-one-request-rejected` | `f50b34c` | ported | `Iam/UpdateRoleSigninDurationWithResetInOneRequestRejected.cs` |
| `iam.update-service-linked-role-unmodifiable-rejected` | `4df2823` | not ported | IAM service-linked roles (not implemented yet) |
| `iam.update-signing-certificate-invalid-status-value-rejected` | `abd0811` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.update-ssh-public-key-invalid-status-value-rejected` | `4df2823` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.update-user-attributes` | `4df2823` | ported | `Iam/UpdateUserAttributes.cs` |
| `iam.update-user-new-path-over-512-rejected-and-user-stays-put` | `8105249` | ported | `Iam/UpdateUserNewPathOver512RejectedAndUserStaysPut.cs` |
| `iam.update-user-rename` | `4df2823` | ported | `Iam/UpdateUserRename.cs` |
| `iam.update-user-rename-carries-access-keys-and-group-membership` | `4df2823` | ported | `Iam/UpdateUserRenameCarriesAccessKeysAndGroupMembership.cs` |
| `iam.update-user-rename-conflict-rejected` | `4df2823` | ported | `Iam/UpdateUserRenameConflictRejected.cs` |
| `iam.upload-server-certificate-chain-length-bounds-rejected` | `8105249` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.upload-server-certificate-private-key-outside-charset-rejected` | `8105249` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.upload-signing-certificate-malformed-body-rejected` | `abd0811` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.upload-ssh-public-key-malformed-body-rejected` | `4df2823` | not ported | IAM SSH keys, certificates and service-specific credentials (not implemented yet) |
| `iam.user-access-key-round-trips-status-and-never-used` | `5861b92` | ported | `Iam/UserAccessKeyRoundTripsStatusAndNeverUsed.cs` |
| `iam.user-and-role-tag-keys-case-insensitive` | `5861b92` | ported | `Iam/UserAndRoleTagKeysCaseInsensitive.cs` |
| `iam.user-arn-format` | `4df2823` | ported | `Iam/UserArnFormat.cs` |
| `iam.user-identity-policy-inventory-distinguishes-granted-from-bare-users` | `5861b92` | ported | `Iam/UserIdentityPolicyInventoryDistinguishesGrantedFromBareUsers.cs` |
| `iam.user-last-accessed-entities-name-only-that-user` | `8105249` | not ported | IAM last-accessed, credential and account reports (not implemented yet) |
| `iam.user-lifecycle-crud` | `4df2823` | ported | `Iam/UserLifecycleCrud.cs` |
| `iam.user-name-over-64-chars-rejected-and-64-char-user-signs-as-itself` | `8105249` | ported | `Iam/UserNameOver64CharsRejectedAnd64CharUserSignsAsItself.cs` |
| `iam.user-path-scoped-grant-follows-the-users-path-rejected` | `f50b34c` | ported | `Iam/UserPathScopedGrantFollowsTheUsersPathRejected.cs` |
| `iam.user-permissions-boundary-invalid-arn-rejected` | `4df2823` | ported | `Iam/UserPermissionsBoundaryInvalidArnRejected.cs` |
| `iam.user-permissions-boundary-lifecycle` | `4df2823` | ported | `Iam/UserPermissionsBoundaryLifecycle.cs` |
| `iam.user-with-path` | `4df2823` | ported | `Iam/UserWithPath.cs` |
| `iam.virtual-mfa-device-lifecycle` | `4df2823` | not ported | IAM MFA devices (not implemented yet) |
| `iam.virtual-mfa-device-server-generated-seed-and-qrcode-contract` | `4df2823` | not ported | IAM MFA devices (not implemented yet) |
| `iam.webidentity-federation-double-toggle-rejected` | `4df2823` | not ported | IAM outbound web identity federation (not implemented yet) |
| `iam.workload-identity-provider-name-reused-after-deletion-gets-new-id` | `f50b34c` | not ported | IAM workload identity (not implemented yet) |
| `iam.workload-identity-provider-trust-domain-taken-refused` | `f50b34c` | not ported | IAM workload identity (not implemented yet) |
| `iam.workload-identity-template-create-time-attestation-policy-is-superseded-by-put` | `8105249` | not ported | IAM workload identity (not implemented yet) |
| `iam.workload-identity-template-tag-key-differing-only-in-case-rejected` | `8105249` | not ported | IAM workload identity (not implemented yet) |
| `iam.workload-identity-template-untag-restores-prior-tag-set` | `8105249` | not ported | IAM workload identity (not implemented yet) |

## behavioral/sts

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `sts.a-chained-session-outlasts-the-parent-role-and-expires-later-than-the-parent-session` | `4df2823` | ported | `Sts/AChainedSessionOutlastsTheParentRoleAndExpiresLaterThanTheParentSession.cs` |
| `sts.access-key-quota-enforced-under-concurrent-creation` | `4df2823` | ported | `Sts/AccessKeyQuotaEnforcedUnderConcurrentCreation.cs` |
| `sts.assume-role-arn-pattern-validation-rejected` | `4df2823` | ported | `Sts/AssumeRoleArnPatternValidationRejected.cs` |
| `sts.assume-role-authorization-precedes-policy-parsing` | `4df2823` | ported | `Sts/AssumeRoleAuthorizationPrecedesPolicyParsing.cs` |
| `sts.assume-role-chaining-caps-duration-at-one-hour` | `4df2823` | ported | `Sts/AssumeRoleChainingCapsDurationAtOneHour.cs` |
| `sts.assume-role-concurrent-calls-produce-unique-credentials` | `4df2823` | ported | `Sts/AssumeRoleConcurrentCallsProduceUniqueCredentials.cs` |
| `sts.assume-role-credentials-expiration-anchored-to-requested-duration` | `4df2823` | ported | `Sts/AssumeRoleCredentialsExpirationAnchoredToRequestedDuration.cs` |
| `sts.assume-role-credentials-usable-until-expiration-boundary` | `4df2823` | ported | `Sts/AssumeRoleCredentialsUsableUntilExpirationBoundary.cs` |
| `sts.assume-role-credentials-valid-until-exact-expiration-timestamp` | `4df2823` | ported | `Sts/AssumeRoleCredentialsValidUntilExactExpirationTimestamp.cs` |
| `sts.assume-role-default-duration-is-one-hour` | `4df2823` | ported | `Sts/AssumeRoleDefaultDurationIsOneHour.cs` |
| `sts.assume-role-duplicate-tag-keys-rejected` | `4df2823` | ported | `Sts/AssumeRoleDuplicateTagKeysRejected.cs` |
| `sts.assume-role-duration-exceeds-max-rejected` | `4df2823` | ported | `Sts/AssumeRoleDurationExceedsMaxRejected.cs` |
| `sts.assume-role-duration-exceeds-role-max-session-duration-rejected` | `4df2823` | ported | `Sts/AssumeRoleDurationExceedsRoleMaxSessionDurationRejected.cs` |
| `sts.assume-role-expiration-is-issuance-plus-requested-duration` | `4df2823` | ported | `Sts/AssumeRoleExpirationIsIssuancePlusRequestedDuration.cs` |
| `sts.assume-role-external-id-invalid-characters-rejected` | `abd0811` | ported | `Sts/AssumeRoleExternalIdInvalidCharactersRejected.cs` |
| `sts.assume-role-external-id-mismatch-rejected` | `4df2823` | ported | `Sts/AssumeRoleExternalIdMismatchRejected.cs` |
| `sts.assume-role-external-id-required-denied` | `4df2823` | ported | `Sts/AssumeRoleExternalIdRequiredDenied.cs` |
| `sts.assume-role-external-id-success-with-correct-id` | `4df2823` | ported | `Sts/AssumeRoleExternalIdSuccessWithCorrectId.cs` |
| `sts.assume-role-foreign-account-role-denied` | `4df2823` | ported | `Sts/AssumeRoleForeignAccountRoleDenied.cs` |
| `sts.assume-role-invalid-session-name-chars-rejected` | `4df2823` | ported | `Sts/AssumeRoleInvalidSessionNameCharsRejected.cs` |
| `sts.assume-role-malformed-session-policy-rejected` | `4df2823` | ported | `Sts/AssumeRoleMalformedSessionPolicyRejected.cs` |
| `sts.assume-role-managed-policy-arns-exceeding-max-count-rejected` | `4df2823` | ported | `Sts/AssumeRoleManagedPolicyArnsExceedingMaxCountRejected.cs` |
| `sts.assume-role-managed-session-policy-with-incomplete-arn-grants-as-completed` | `8105249` | not ported | EC2 and Systems Manager |
| `sts.assume-role-mfa-device-not-enrolled-for-caller-rejected` | `f50b34c` | not ported | IAM MFA devices (not implemented yet) |
| `sts.assume-role-mfa-session-role-mfa-gated-permission-denied` | `f50b34c` | not ported | IAM MFA devices (not implemented yet) |
| `sts.assume-role-nonexistent-role-denied` | `4df2823` | ported | `Sts/AssumeRoleNonexistentRoleDenied.cs` |
| `sts.assume-role-packed-policy-too-large-rejected` | `4df2823` | ported | `Sts/AssumeRolePackedPolicyTooLargeRejected.cs` |
| `sts.assume-role-replayed-mfa-token-code-rejected` | `f50b34c` | not ported | IAM MFA devices (not implemented yet) |
| `sts.assume-role-session-name-empty-vs-absent-distinction` | `4df2823` | ported | `Sts/AssumeRoleSessionNameEmptyVsAbsentDistinction.cs` |
| `sts.assume-role-session-name-unicode-preserved-in-arn` | `4df2823` | ported | `Sts/AssumeRoleSessionNameUnicodePreservedInArn.cs` |
| `sts.assume-role-session-policy-action-wildcard-granularity` | `abd0811` | ported | `Sts/AssumeRoleSessionPolicyActionWildcardGranularity.cs` |
| `sts.assume-role-session-policy-arn-naming-a-missing-policy-rejected` | `8105249` | ported | `Sts/AssumeRoleSessionPolicyArnNamingAMissingPolicyRejected.cs` |
| `sts.assume-role-session-policy-arns-intersect-role-permissions` | `abd0811` | ported | `Sts/AssumeRoleSessionPolicyArnsIntersectRolePermissions.cs` |
| `sts.assume-role-session-policy-cannot-exceed-role-permissions` | `4df2823` | ported | `Sts/AssumeRoleSessionPolicyCannotExceedRolePermissions.cs` |
| `sts.assume-role-session-policy-cannot-exceed-role-permissions-denied` | `4df2823` | known gap: Other | `Sts/AssumeRoleSessionPolicyCannotExceedRolePermissionsDenied.cs` |
| `sts.assume-role-session-policy-explicit-deny-wins` | `4df2823` | ported | `Sts/AssumeRoleSessionPolicyExplicitDenyWins.cs` |
| `sts.assume-role-session-policy-intersection-allows-and-denies` | `abd0811` | ported | `Sts/AssumeRoleSessionPolicyIntersectionAllowsAndDenies.cs` |
| `sts.assume-role-session-policy-over-max-length-rejected` | `4df2823` | ported | `Sts/AssumeRoleSessionPolicyOverMaxLengthRejected.cs` |
| `sts.assume-role-session-tag-decides-policy-condition` | `4df2823` | ported | `Sts/AssumeRoleSessionTagDecidesPolicyCondition.cs` |
| `sts.assume-role-session-tag-empty-string-value-preserved` | `4df2823` | ported | `Sts/AssumeRoleSessionTagEmptyStringValuePreserved.cs` |
| `sts.assume-role-session-tag-key-with-reserved-aws-prefix-rejected` | `8105249` | ported | `Sts/AssumeRoleSessionTagKeyWithReservedAwsPrefixRejected.cs` |
| `sts.assume-role-session-tag-keys-differing-only-in-case-rejected` | `8105249` | ported | `Sts/AssumeRoleSessionTagKeysDifferingOnlyInCaseRejected.cs` |
| `sts.assume-role-session-tag-unicode-value-round-trip` | `4df2823` | ported | `Sts/AssumeRoleSessionTagUnicodeValueRoundTrip.cs` |
| `sts.assume-role-session-tag-value-exceeds-max-length-rejected` | `4df2823` | ported | `Sts/AssumeRoleSessionTagValueExceedsMaxLengthRejected.cs` |
| `sts.assume-role-session-tags-require-tag-session-permission` | `4df2823` | ported | `Sts/AssumeRoleSessionTagsRequireTagSessionPermission.cs` |
| `sts.assume-role-session-tags-unicode-value-round-trip` | `4df2823` | known gap: Other | `Sts/AssumeRoleSessionTagsUnicodeValueRoundTrip.cs` |
| `sts.assume-role-source-identity-echoed` | `4df2823` | not ported | CloudTrail |
| `sts.assume-role-source-identity-invalid-characters-rejected` | `abd0811` | ported | `Sts/AssumeRoleSourceIdentityInvalidCharactersRejected.cs` |
| `sts.assume-role-transitive-tag-survives-role-chaining` | `4df2823` | ported | `Sts/AssumeRoleTransitiveTagSurvivesRoleChaining.cs` |
| `sts.assume-role-trust-policy-mfa-condition-refuses-non-mfa-assume` | `4df2823` | ported | `Sts/AssumeRoleTrustPolicyMfaConditionRefusesNonMfaAssume.cs` |
| `sts.assume-role-trust-policy-principal-arn-condition-enforced` | `4df2823` | ported | `Sts/AssumeRoleTrustPolicyPrincipalArnConditionEnforced.cs` |
| `sts.assume-role-trust-policy-principal-restriction-enforced` | `4df2823` | ported | `Sts/AssumeRoleTrustPolicyPrincipalRestrictionEnforced.cs` |
| `sts.assume-role-trust-policy-session-name-condition-enforced` | `4df2823` | ported | `Sts/AssumeRoleTrustPolicySessionNameConditionEnforced.cs` |
| `sts.assume-role-with-saml-duration-above-role-max-session-duration-rejected` | `8105249` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `sts.assume-role-with-saml-expired-assertion-rejected` | `4df2823` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `sts.assume-role-with-saml-expired-token-rejected` | `4df2823` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `sts.assume-role-with-saml-forged-assertion-rejected` | `4df2823` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `sts.assume-role-with-saml-idp-rejected-claim-denied` | `4df2823` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `sts.assume-role-with-saml-invalid-identity-token-rejected` | `4df2823` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `sts.assume-role-with-saml-issues-credentials-bound-to-the-signed-assertion` | `f50b34c` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `sts.assume-role-with-saml-non-base64-assertion-rejected` | `4df2823` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `sts.assume-role-with-saml-principal-arn-control-character-rejected` | `763441b` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `sts.assume-role-with-saml-provider-deleted-blocked` | `4df2823` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `sts.assume-role-with-saml-rejects-xpath-based-transforms` | `4df2823` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `sts.assume-role-with-saml-returns-role-id-and-assumed-role-arn` | `f50b34c` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `sts.assume-role-with-saml-role-attribute-with-several-pairs-serves-each-listed-role` | `8105249` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `sts.assume-role-with-saml-session-get-federation-token-rejected` | `f50b34c` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `sts.assume-role-with-saml-session-policy-over-max-length-rejected` | `abd0811` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `sts.assume-role-with-web-identity-defaults-to-a-one-hour-session` | `f50b34c` | not ported | Cognito user or identity pools |
| `sts.assume-role-with-web-identity-duration-exceeds-max-rejected` | `abd0811` | not ported | IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) |
| `sts.assume-role-with-web-identity-eleventh-managed-session-policy-rejected` | `8105249` | not ported | Cognito user or identity pools |
| `sts.assume-role-with-web-identity-expired-token-rejected` | `4df2823` | not ported | Cognito user or identity pools |
| `sts.assume-role-with-web-identity-forged-token-rejected` | `4df2823` | not ported | IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) |
| `sts.assume-role-with-web-identity-inline-policy-with-incomplete-arn-rejected` | `8105249` | not ported | Cognito user or identity pools |
| `sts.assume-role-with-web-identity-invalid-session-name-rejected` | `4df2823` | not ported | Cognito user or identity pools |
| `sts.assume-role-with-web-identity-invalid-token-format-rejected` | `4df2823` | not ported | Cognito user or identity pools |
| `sts.assume-role-with-web-identity-minimum-session-token-size-exceeds-max-rejected` | `abd0811` | not ported | IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) |
| `sts.assume-role-with-web-identity-nonexistent-role-denied` | `4df2823` | not ported | IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) |
| `sts.assume-role-with-web-identity-oidc-provider-deleted-blocked` | `4df2823` | not ported | IAM OIDC providers and AssumeRoleWithWebIdentity (not implemented yet) |
| `sts.assume-role-with-web-identity-omitted-duration-defaults-to-one-hour` | `f50b34c` | not ported | Cognito user or identity pools |
| `sts.assume-role-with-web-identity-role-arn-in-another-partition-rejected` | `f50b34c` | not ported | Cognito user or identity pools |
| `sts.assume-role-with-web-identity-session-arn-repeats-the-role-partition` | `f50b34c` | not ported | Cognito user or identity pools |
| `sts.assume-role-with-web-identity-session-get-session-token-rejected` | `f50b34c` | not ported | Cognito user or identity pools |
| `sts.assume-role-with-web-identity-session-name-shapes-the-assumed-role-arn-and-id` | `f50b34c` | not ported | Cognito user or identity pools |
| `sts.assume-role-with-web-identity-session-policy-withholds-a-role-permission-rejected` | `f50b34c` | not ported | Cognito user or identity pools |
| `sts.assume-role-with-web-identity-unsigned-request-vends-usable-credentials` | `f50b34c` | not ported | Cognito user or identity pools |
| `sts.assume-role-wrong-mfa-token-code-rejected` | `f50b34c` | not ported | IAM MFA devices (not implemented yet) |
| `sts.assume-root-duration-exceeds-max-rejected` | `5861b92` | not ported | AWS Organizations features and AssumeRoot (not implemented yet) |
| `sts.assume-root-malformed-target-principal-rejected` | `5861b92` | not ported | AWS Organizations features and AssumeRoot (not implemented yet) |
| `sts.assume-root-task-policy-arn-not-a-root-task-policy-rejected` | `5861b92` | not ported | AWS Organizations features and AssumeRoot (not implemented yet) |
| `sts.assumed-role-arn-omits-the-role-path-and-honours-a-raised-max-session-duration` | `4df2823` | ported | `Sts/AssumedRoleArnOmitsTheRolePathAndHonoursARaisedMaxSessionDuration.cs` |
| `sts.assumed-role-session-lacks-the-callers-own-permissions-denied` | `8105249` | ported | `Sts/AssumedRoleSessionLacksTheCallersOwnPermissionsDenied.cs` |
| `sts.chained-assume-role-drops-the-caller-session-policy-while-scoped-credentials-keep-it` | `8105249` | ported | `Sts/ChainedAssumeRoleDropsTheCallerSessionPolicyWhileScopedCredentialsKeepIt.cs` |
| `sts.chained-role-own-tag-replaced-by-an-inherited-transitive-tag-denied` | `8105249` | ported | `Sts/ChainedRoleOwnTagReplacedByAnInheritedTransitiveTagDenied.cs` |
| `sts.chained-session-carries-the-second-role-identity-and-its-deletion-refuses-the-first-session` | `4df2823` | ported | `Sts/ChainedSessionCarriesTheSecondRoleIdentityAndItsDeletionRefusesTheFirstSession.cs` |
| `sts.chained-session-tag-redefining-an-inherited-transitive-key-rejected` | `f50b34c` | ported | `Sts/ChainedSessionTagRedefiningAnInheritedTransitiveKeyRejected.cs` |
| `sts.concurrent-assume-role-session-tag-updates-do-not-leak-across-sessions` | `4df2823` | ported | `Sts/ConcurrentAssumeRoleSessionTagUpdatesDoNotLeakAcrossSessions.cs` |
| `sts.concurrent-get-federation-token-calls-produce-independent-policies` | `4df2823` | not ported | Secrets Manager |
| `sts.concurrent-get-federation-token-calls-with-same-name-produce-independent-sessions` | `4df2823` | ported | `Sts/ConcurrentGetFederationTokenCallsWithSameNameProduceIndependentSessions.cs` |
| `sts.concurrent-role-trust-policy-update-and-assume-role-race-consistent` | `4df2823` | ported | `Sts/ConcurrentRoleTrustPolicyUpdateAndAssumeRoleRaceConsistent.cs` |
| `sts.decode-authorization-message-invalid-rejected` | `4df2823` | not ported | EC2 and Systems Manager |
| `sts.decode-authorization-message-length-exceeds-max-rejected` | `abd0811` | ported | `Sts/DecodeAuthorizationMessageLengthExceedsMaxRejected.cs` |
| `sts.decode-authorization-message-rejects-realistic-fake-blob` | `4df2823` | ported | `Sts/DecodeAuthorizationMessageRejectsRealisticFakeBlob.cs` |
| `sts.decode-authorization-message-round-trip` | `4df2823` | not ported | EC2 and Systems Manager |
| `sts.deleting-the-role-invalidates-credentials-already-issued-and-recreating-it-by-name-does-not-restore-them` | `4df2823` | ported | `Sts/DeletingTheRoleInvalidatesCredentialsAlreadyIssuedAndRecreatingItByNameDoesNotRestoreThem.cs` |
| `sts.e2e-access-key-lifecycle-independent-of-session-token-validity` | `4df2823` | ported | `Sts/E2eAccessKeyLifecycleIndependentOfSessionTokenValidity.cs` |
| `sts.e2e-assume-role-oversized-session-policy-rejected` | `4df2823` | ported | `Sts/E2eAssumeRoleOversizedSessionPolicyRejected.cs` |
| `sts.e2e-assume-role-session-tag-propagates-to-resource-access` | `4df2823` | ported | `Sts/E2eAssumeRoleSessionTagPropagatesToResourceAccess.cs` |
| `sts.e2e-federation-token-policy-restricts-then-expires` | `4df2823` | ported | `Sts/E2eFederationTokenPolicyRestrictsThenExpires.cs` |
| `sts.e2e-federation-token-policy-scopes-down-then-expires` | `4df2823` | ported | `Sts/E2eFederationTokenPolicyScopesDownThenExpires.cs` |
| `sts.e2e-role-lifecycle-assume-use-delete-revokes-future-assumption` | `4df2823` | ported | `Sts/E2eRoleLifecycleAssumeUseDeleteRevokesFutureAssumption.cs` |
| `sts.e2e-session-tag-propagation-through-role-chain` | `4df2823` | ported | `Sts/E2eSessionTagPropagationThroughRoleChain.cs` |
| `sts.e2e-temporary-credentials-expire-and-become-unusable` | `4df2823` | ported | `Sts/E2eTemporaryCredentialsExpireAndBecomeUnusable.cs` |
| `sts.encoded-authorization-failure-message-decodes-to-the-denied-principal-and-action` | `4df2823` | not ported | EC2 and Systems Manager |
| `sts.federation-token-credentials-expiration-anchored-to-requested-duration` | `4df2823` | ported | `Sts/FederationTokenCredentialsExpirationAnchoredToRequestedDuration.cs` |
| `sts.federation-token-session-policy-scope-and-expiration-at-requested-duration` | `4df2823` | ported | `Sts/FederationTokenSessionPolicyScopeAndExpirationAtRequestedDuration.cs` |
| `sts.forged-credentials-rejected` | `4df2823` | known gap: Other | `Sts/ForgedCredentialsRejected.cs` |
| `sts.get-access-key-info-invalid-characters-rejected` | `abd0811` | ported | `Sts/GetAccessKeyInfoInvalidCharactersRejected.cs` |
| `sts.get-access-key-info-malformed-key-rejected` | `4df2823` | ported | `Sts/GetAccessKeyInfoMalformedKeyRejected.cs` |
| `sts.get-access-key-info-names-the-account-of-a-key-set-inactive` | `8105249` | ported | `Sts/GetAccessKeyInfoNamesTheAccountOfAKeySetInactive.cs` |
| `sts.get-access-key-info-persists-after-key-deletion` | `4df2823` | ported | `Sts/GetAccessKeyInfoPersistsAfterKeyDeletion.cs` |
| `sts.get-access-key-info-resolves-temporary-asia-key` | `4df2823` | ported | `Sts/GetAccessKeyInfoResolvesTemporaryAsiaKey.cs` |
| `sts.get-access-key-info-returns-correct-account` | `4df2823` | ported | `Sts/GetAccessKeyInfoReturnsCorrectAccount.cs` |
| `sts.get-access-key-info-round-trip-preserves-account-id` | `4df2823` | ported | `Sts/GetAccessKeyInfoRoundTripPreservesAccountId.cs` |
| `sts.get-caller-identity-account-id-matches-across-credential-types-workflow` | `4df2823` | ported | `Sts/GetCallerIdentityAccountIdMatchesAcrossCredentialTypesWorkflow.cs` |
| `sts.get-caller-identity-answers-through-an-explicit-deny` | `f50b34c` | ported | `Sts/GetCallerIdentityAnswersThroughAnExplicitDeny.cs` |
| `sts.get-caller-identity-cannot-be-denied-by-policy` | `4df2823` | ported | `Sts/GetCallerIdentityCannotBeDeniedByPolicy.cs` |
| `sts.get-caller-identity-is-stable-across-calls` | `4df2823` | ported | `Sts/GetCallerIdentityIsStableAcrossCalls.cs` |
| `sts.get-caller-identity-reflects-assumed-role-session` | `4df2823` | ported | `Sts/GetCallerIdentityReflectsAssumedRoleSession.cs` |
| `sts.get-caller-identity-reflects-iam-user` | `4df2823` | ported | `Sts/GetCallerIdentityReflectsIamUser.cs` |
| `sts.get-caller-identity-rejects-tampered-session-token` | `4df2823` | ported | `Sts/GetCallerIdentityRejectsTamperedSessionToken.cs` |
| `sts.get-caller-identity-rejects-wrong-secret-key` | `4df2823` | ported | `Sts/GetCallerIdentityRejectsWrongSecretKey.cs` |
| `sts.get-caller-identity-unsigned-request-rejected` | `4df2823` | known gap: Other | `Sts/GetCallerIdentityUnsignedRequestRejected.cs` |
| `sts.get-caller-identity-userid-matches-created-role-id` | `4df2823` | ported | `Sts/GetCallerIdentityUseridMatchesCreatedRoleId.cs` |
| `sts.get-delegated-access-token-returns-usable-credentials` | `4df2823` | not ported | IAM delegation requests (not implemented yet) |
| `sts.get-delegated-access-token-without-required-permission-denied` | `4df2823` | not ported | IAM delegation requests (not implemented yet) |
| `sts.get-federation-token-cannot-be-called-by-role-session` | `4df2823` | ported | `Sts/GetFederationTokenCannotBeCalledByRoleSession.cs` |
| `sts.get-federation-token-cannot-call-iam-denied` | `4df2823` | ported | `Sts/GetFederationTokenCannotCallIamDenied.cs` |
| `sts.get-federation-token-duration-reflected-in-expiration` | `4df2823` | ported | `Sts/GetFederationTokenDurationReflectedInExpiration.cs` |
| `sts.get-federation-token-expiration-boundary-enforced` | `4df2823` | ported | `Sts/GetFederationTokenExpirationBoundaryEnforced.cs` |
| `sts.get-federation-token-invalid-name-rejected` | `4df2823` | ported | `Sts/GetFederationTokenInvalidNameRejected.cs` |
| `sts.get-federation-token-malformed-policy-rejected` | `4df2823` | ported | `Sts/GetFederationTokenMalformedPolicyRejected.cs` |
| `sts.get-federation-token-name-special-chars-preserved-in-arn` | `4df2823` | ported | `Sts/GetFederationTokenNameSpecialCharsPreservedInArn.cs` |
| `sts.get-federation-token-no-policy-grants-no-permissions` | `4df2823` | ported | `Sts/GetFederationTokenNoPolicyGrantsNoPermissions.cs` |
| `sts.get-federation-token-packed-policy-too-large-rejected` | `4df2823` | ported | `Sts/GetFederationTokenPackedPolicyTooLargeRejected.cs` |
| `sts.get-federation-token-policy-caps-caller-permissions` | `4df2823` | ported | `Sts/GetFederationTokenPolicyCapsCallerPermissions.cs` |
| `sts.get-federation-token-policy-document-unicode-round-trip` | `4df2823` | ported | `Sts/GetFederationTokenPolicyDocumentUnicodeRoundTrip.cs` |
| `sts.get-federation-token-policy-over-max-length-rejected` | `4df2823` | ported | `Sts/GetFederationTokenPolicyOverMaxLengthRejected.cs` |
| `sts.get-federation-token-returns-federated-user` | `4df2823` | ported | `Sts/GetFederationTokenReturnsFederatedUser.cs` |
| `sts.get-federation-token-session-calls-to-sts-operations` | `5861b92` | ported | `Sts/GetFederationTokenSessionCallsToStsOperations.cs` |
| `sts.get-federation-token-session-policy-incomplete-arn-rejected` | `8105249` | ported | `Sts/GetFederationTokenSessionPolicyIncompleteArnRejected.cs` |
| `sts.get-federation-token-session-tag-keys-differing-only-in-case-rejected` | `8105249` | ported | `Sts/GetFederationTokenSessionTagKeysDifferingOnlyInCaseRejected.cs` |
| `sts.get-federation-token-tags-exceeding-max-count-rejected` | `abd0811` | ported | `Sts/GetFederationTokenTagsExceedingMaxCountRejected.cs` |
| `sts.get-federation-token-without-policy-denies-actions` | `4df2823` | ported | `Sts/GetFederationTokenWithoutPolicyDeniesActions.cs` |
| `sts.get-scoped-credentials-allow-all-scope-cannot-add-an-action-denied` | `f50b34c` | ported | `Sts/GetScopedCredentialsAllowAllScopeCannotAddAnActionDenied.cs` |
| `sts.get-session-token-cannot-call-other-sts-operations` | `4df2823` | ported | `Sts/GetSessionTokenCannotCallOtherStsOperations.cs` |
| `sts.get-session-token-credentials-invalid-after-expiration-boundary` | `4df2823` | ported | `Sts/GetSessionTokenCredentialsInvalidAfterExpirationBoundary.cs` |
| `sts.get-session-token-default-duration-is-twelve-hours` | `4df2823` | ported | `Sts/GetSessionTokenDefaultDurationIsTwelveHours.cs` |
| `sts.get-session-token-duration-below-minimum-rejected` | `4df2823` | ported | `Sts/GetSessionTokenDurationBelowMinimumRejected.cs` |
| `sts.get-session-token-duration-exceeds-max-rejected` | `abd0811` | ported | `Sts/GetSessionTokenDurationExceedsMaxRejected.cs` |
| `sts.get-session-token-duration-reflected-in-expiration` | `4df2823` | ported | `Sts/GetSessionTokenDurationReflectedInExpiration.cs` |
| `sts.get-session-token-expiration-timestamp-precision-preserved` | `4df2823` | ported | `Sts/GetSessionTokenExpirationTimestampPrecisionPreserved.cs` |
| `sts.get-session-token-invalid-mfa-code-rejected` | `4df2823` | not ported | IAM MFA devices (not implemented yet) |
| `sts.get-session-token-issued-to-a-user-with-no-policies` | `f50b34c` | ported | `Sts/GetSessionTokenIssuedToAUserWithNoPolicies.cs` |
| `sts.get-session-token-mfa-context-satisfies-mfa-conditioned-policy` | `f50b34c` | not ported | IAM MFA devices (not implemented yet) |
| `sts.get-session-token-minimum-session-token-size-exceeds-max-rejected` | `abd0811` | ported | `Sts/GetSessionTokenMinimumSessionTokenSizeExceedsMaxRejected.cs` |
| `sts.get-session-token-rejected-for-assumed-role-session` | `4df2823` | ported | `Sts/GetSessionTokenRejectedForAssumedRoleSession.cs` |
| `sts.get-session-token-returns-usable-credentials` | `4df2823` | ported | `Sts/GetSessionTokenReturnsUsableCredentials.cs` |
| `sts.get-session-token-session-calls-to-iam-and-sts-operations` | `5861b92` | ported | `Sts/GetSessionTokenSessionCallsToIamAndStsOperations.cs` |
| `sts.get-session-token-still-issued-under-an-explicit-deny-of-its-action` | `8105249` | ported | `Sts/GetSessionTokenStillIssuedUnderAnExplicitDenyOfItsAction.cs` |
| `sts.get-web-identity-token-duration-escalation-rejected` | `4df2823` | not ported | IAM outbound web identity federation (not implemented yet) |
| `sts.get-web-identity-token-duration-exceeds-max-rejected` | `4df2823` | not ported | IAM outbound web identity federation (not implemented yet) |
| `sts.get-web-identity-token-outbound-federation-disabled-blocked` | `4df2823` | not ported | IAM outbound web identity federation (not implemented yet) |
| `sts.get-web-identity-token-outbound-federation-disabled-rejected` | `4df2823` | not ported | IAM outbound web identity federation (not implemented yet) |
| `sts.get-web-identity-token-payload-size-exceeded-rejected` | `4df2823` | not ported | IAM outbound web identity federation (not implemented yet) |
| `sts.get-web-identity-token-rejected-by-assume-role-with-web-identity` | `4df2823` | not ported | IAM outbound web identity federation (not implemented yet) |
| `sts.get-web-identity-token-returns-valid-jwt-structure` | `4df2823` | not ported | IAM outbound web identity federation (not implemented yet) |
| `sts.get-web-identity-token-session-duration-escalation-rejected` | `4df2823` | not ported | IAM outbound web identity federation (not implemented yet) |
| `sts.get-web-identity-token-ttl-matches-requested-duration` | `4df2823` | not ported | IAM outbound web identity federation (not implemented yet) |
| `sts.iam-serves-a-session-token-minted-with-a-virtual-mfa-code-and-refuses-the-plain-one` | `f50b34c` | not ported | IAM MFA devices (not implemented yet) |
| `sts.in-flight-session-denied-after-a-revoke-older-sessions-policy-is-attached-to-the-role` | `4df2823` | ported | `Sts/InFlightSessionDeniedAfterARevokeOlderSessionsPolicyIsAttachedToTheRole.cs` |
| `sts.issue-workload-identity-context-from-a-customer-role-session-rejected` | `8105249` | not ported | IAM workload identity (not implemented yet) |
| `sts.managed-policy-arn-and-inline-session-policy-intersect-to-the-narrower-of-the-two` | `4df2823` | ported | `Sts/ManagedPolicyArnAndInlineSessionPolicyIntersectToTheNarrowerOfTheTwo.cs` |
| `sts.mfa-assumed-role-session-still-served-after-its-device-is-deleted` | `8105249` | not ported | IAM MFA devices (not implemented yet) |
| `sts.mfa-conditioned-role-assumable-only-with-a-real-virtual-mfa-device-token` | `4df2823` | not ported | IAM MFA devices (not implemented yet) |
| `sts.mfa-gated-deactivate-mfa-device-rejected-without-an-mfa-session` | `f50b34c` | not ported | IAM MFA devices (not implemented yet) |
| `sts.permissions-boundary-denies-an-action-the-roles-own-identity-policy-allows` | `4df2823` | ported | `Sts/PermissionsBoundaryDeniesAnActionTheRolesOwnIdentityPolicyAllows.cs` |
| `sts.presigned-get-caller-identity-url-is-authenticated-by-query-string-sigv4` | `4df2823` | ported | `Sts/PresignedGetCallerIdentityUrlIsAuthenticatedByQueryStringSigv4.cs` |
| `sts.principal-arn-condition-resolves-to-the-role-arn-not-the-session-arn` | `4df2823` | ported | `Sts/PrincipalArnConditionResolvesToTheRoleArnNotTheSessionArn.cs` |
| `sts.principal-type-condition-distinguishes-an-assumed-role-from-a-federated-user` | `4df2823` | ported | `Sts/PrincipalTypeConditionDistinguishesAnAssumedRoleFromAFederatedUser.cs` |
| `sts.refreshed-role-session-gets-a-new-access-key-and-the-earlier-one-keeps-working` | `8105249` | ported | `Sts/RefreshedRoleSessionGetsANewAccessKeyAndTheEarlierOneKeepsWorking.cs` |
| `sts.role-chain-with-a-conflicting-source-identity-denied-and-the-matching-one-permitted` | `4df2823` | ported | `Sts/RoleChainWithAConflictingSourceIdentityDeniedAndTheMatchingOnePermitted.cs` |
| `sts.role-tag-key-named-transitive-never-reaches-a-chained-session-denied` | `8105249` | ported | `Sts/RoleTagKeyNamedTransitiveNeverReachesAChainedSessionDenied.cs` |
| `sts.saml-exchange-with-own-signed-assertion-vends-working-role-credentials` | `f50b34c` | not ported | IAM SAML providers and AssumeRoleWithSAML (not implemented yet) |
| `sts.scoped-credentials-cannot-outlive-the-calling-session` | `f50b34c` | ported | `Sts/ScopedCredentialsCannotOutliveTheCallingSession.cs` |
| `sts.scoped-credentials-duration-seconds-range-rejected` | `f50b34c` | ported | `Sts/ScopedCredentialsDurationSecondsRangeRejected.cs` |
| `sts.scoped-credentials-fourth-scope-down-layer-rejected` | `f50b34c` | ported | `Sts/ScopedCredentialsFourthScopeDownLayerRejected.cs` |
| `sts.scoped-credentials-ignore-a-source-identity-sent-with-the-request` | `8105249` | ported | `Sts/ScopedCredentialsIgnoreASourceIdentitySentWithTheRequest.cs` |
| `sts.scoped-credentials-ignore-session-tags-sent-with-the-request` | `8105249` | ported | `Sts/ScopedCredentialsIgnoreSessionTagsSentWithTheRequest.cs` |
| `sts.scoped-credentials-layer-a-narrower-policy-on-the-same-session` | `f50b34c` | ported | `Sts/ScopedCredentialsLayerANarrowerPolicyOnTheSameSession.cs` |
| `sts.scoped-credentials-of-an-mfa-session-token-keep-its-multi-factor-context` | `f50b34c` | not ported | IAM MFA devices (not implemented yet) |
| `sts.scoped-credentials-policy-and-description-character-edges` | `f50b34c` | ported | `Sts/ScopedCredentialsPolicyAndDescriptionCharacterEdges.cs` |
| `sts.scoped-credentials-policy-incomplete-arn-rejected` | `8105249` | ported | `Sts/ScopedCredentialsPolicyIncompleteArnRejected.cs` |
| `sts.scoped-credentials-policy-length-and-duration-range-edges` | `f50b34c` | ported | `Sts/ScopedCredentialsPolicyLengthAndDurationRangeEdges.cs` |
| `sts.scoped-credentials-policy-rejects-characters-outside-its-range` | `f50b34c` | ported | `Sts/ScopedCredentialsPolicyRejectsCharactersOutsideItsRange.cs` |
| `sts.scoped-credentials-refuse-a-session-token-past-its-size-limit` | `f50b34c` | ported | `Sts/ScopedCredentialsRefuseASessionTokenPastItsSizeLimit.cs` |
| `sts.scoped-credentials-reject-an-invalid-scope-down-policy-document` | `f50b34c` | ported | `Sts/ScopedCredentialsRejectAnInvalidScopeDownPolicyDocument.cs` |
| `sts.scoped-credentials-session-description-length-rejected` | `f50b34c` | ported | `Sts/ScopedCredentialsSessionDescriptionLengthRejected.cs` |
| `sts.scoped-credentials-without-policy-or-duration-rejected` | `f50b34c` | ported | `Sts/ScopedCredentialsWithoutPolicyOrDurationRejected.cs` |
| `sts.scoped-session-description-length-bounds-rejected` | `f50b34c` | ported | `Sts/ScopedSessionDescriptionLengthBoundsRejected.cs` |
| `sts.scoped-session-description-length-bounds-rejected-outside-two-to-256` | `f50b34c` | ported | `Sts/ScopedSessionDescriptionLengthBoundsRejectedOutsideTwoTo256.cs` |
| `sts.scoped-session-description-outside-latin1-printables-rejected` | `f50b34c` | ported | `Sts/ScopedSessionDescriptionOutsideLatin1PrintablesRejected.cs` |
| `sts.scoped-session-description-rejects-the-gap-between-tilde-and-inverted-exclamation` | `f50b34c` | ported | `Sts/ScopedSessionDescriptionRejectsTheGapBetweenTildeAndInvertedExclamation.cs` |
| `sts.server-side-assumed-role-arn-includes-original-session-name-through-chain` | `4df2823` | ported | `Sts/ServerSideAssumedRoleArnIncludesOriginalSessionNameThroughChain.cs` |
| `sts.server-side-source-identity-missing-permission-rejected` | `4df2823` | ported | `Sts/ServerSideSourceIdentityMissingPermissionRejected.cs` |
| `sts.server-side-source-identity-persists-through-role-chain` | `4df2823` | ported | `Sts/ServerSideSourceIdentityPersistsThroughRoleChain.cs` |
| `sts.session-policy-region-condition-rejected-in-one-region-and-permitted-in-another` | `4df2823` | ported | `Sts/SessionPolicyRegionConditionRejectedInOneRegionAndPermittedInAnother.cs` |
| `sts.session-tag-overrides-a-role-tag-of-the-same-key-in-any-case` | `f50b34c` | ported | `Sts/SessionTagOverridesARoleTagOfTheSameKeyInAnyCase.cs` |
| `sts.session-token-credentials-expiration-anchored-to-requested-duration` | `4df2823` | ported | `Sts/SessionTokenCredentialsExpirationAnchoredToRequestedDuration.cs` |
| `sts.session-token-credentials-reach-scoped-and-delegated-token-operations` | `8105249` | not ported | IAM delegation requests (not implemented yet) |
| `sts.session-token-without-mfa-is-refused-by-a-deny-put-on-its-user-after-issuance` | `f50b34c` | ported | `Sts/SessionTokenWithoutMfaIsRefusedByADenyPutOnItsUserAfterIssuance.cs` |
| `sts.tightening-the-trust-policy-does-not-invalidate-an-already-vended-session` | `4df2823` | ported | `Sts/TighteningTheTrustPolicyDoesNotInvalidateAnAlreadyVendedSession.cs` |
| `sts.token-issue-time-deny-reaches-recursively-scoped-credentials-minted-after-its-cutoff` | `f50b34c` | ported | `Sts/TokenIssueTimeDenyReachesRecursivelyScopedCredentialsMintedAfterItsCutoff.cs` |
| `sts.token-issue-time-is-present-only-for-the-temporary-half-of-one-identity` | `4df2823` | ported | `Sts/TokenIssueTimeIsPresentOnlyForTheTemporaryHalfOfOneIdentity.cs` |
| `sts.trust-bundle-publishes-one-thumbprinted-key-per-jwt-signer-of-a-new-provider` | `8105249` | not ported | IAM workload identity (not implemented yet) |
| `sts.trust-bundles-of-a-deleted-workload-identity-provider-rejected` | `8105249` | not ported | IAM workload identity (not implemented yet) |
| `sts.trust-policy-transitive-tag-keys-condition-unlisted-key-denied` | `f50b34c` | ported | `Sts/TrustPolicyTransitiveTagKeysConditionUnlistedKeyDenied.cs` |
| `sts.two-differently-scoped-sessions-used-concurrently-keep-their-own-authorization-outcomes` | `4df2823` | ported | `Sts/TwoDifferentlyScopedSessionsUsedConcurrentlyKeepTheirOwnAuthorizationOutcomes.cs` |
| `sts.userid-condition-matches-the-role-id-and-session-name-composite` | `4df2823` | ported | `Sts/UseridConditionMatchesTheRoleIdAndSessionNameComposite.cs` |
| `sts.userid-deny-naming-an-iam-user-refuses-its-session-token-credentials-denied` | `8105249` | ported | `Sts/UseridDenyNamingAnIamUserRefusesItsSessionTokenCredentialsDenied.cs` |
| `sts.web-identity-exchange-needs-no-signature-while-assume-role-does` | `f50b34c` | not ported | Cognito user or identity pools |
| `sts.web-identity-session-rejected-for-get-session-token-and-get-federation-token` | `f50b34c` | not ported | Cognito user or identity pools |

## behavioral/iam__sts

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `iam__sts.account-principal-trust-without-an-identity-grant-assume-role-denied` | `8105249` | ported | `IamSts/AccountPrincipalTrustWithoutAnIdentityGrantAssumeRoleDenied.cs` |
| `iam__sts.assume-role-minimum-session-token-size-pads-the-issued-token` | `5861b92` | ported | `IamSts/AssumeRoleMinimumSessionTokenSizePadsTheIssuedToken.cs` |
| `iam__sts.get-session-token-minimum-session-token-size-boundary-enforced` | `5861b92` | ported | `IamSts/GetSessionTokenMinimumSessionTokenSizeBoundaryEnforced.cs` |
| `iam__sts.recursive-scoped-credentials-keep-the-parent-session-token-issue-time` | `f50b34c` | ported | `IamSts/RecursiveScopedCredentialsKeepTheParentSessionTokenIssueTime.cs` |
| `iam__sts.role-session-assume-role-on-a-service-linked-role-rejected` | `f50b34c` | not ported | IAM service-linked roles (not implemented yet) |
| `iam__sts.role-session-assumed-with-scoped-credentials-drops-their-scope-down-layer` | `f50b34c` | ported | `IamSts/RoleSessionAssumedWithScopedCredentialsDropsTheirScopeDownLayer.cs` |
| `iam__sts.service-linked-role-from-a-session-without-an-allow-denied` | `8105249` | not ported | IAM service-linked roles (not implemented yet) |
| `iam__sts.trust-naming-a-deleted-user-does-not-admit-its-recreated-namesake-denied` | `8105249` | ported | `IamSts/TrustNamingADeletedUserDoesNotAdmitItsRecreatedNamesakeDenied.cs` |
| `iam__sts.trust-policy-naming-a-user-admits-that-user-without-an-identity-grant` | `8105249` | ported | `IamSts/TrustPolicyNamingAUserAdmitsThatUserWithoutAnIdentityGrant.cs` |

## behavioral/iam__s3

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `iam__s3.bap-e2e-check-s-bucket-access-profiles-lifecycle` | `5861b92` | not ported | CloudFormation stacks |
| `iam__s3.block-public-policy-refuses-a-wildcard-source-vpc-bucket-grant-but-admits-it-as-an-identity-policy` | `5861b92` | ported | `IamS3/BlockPublicPolicyRefusesAWildcardSourceVpcBucketGrantButAdmitsItAsAnIdentityPolicy.cs` |
| `iam__s3.bucket-policy-group-principal-rejected-while-group-policy-grants-member` | `5861b92` | ported | `IamS3/BucketPolicyGroupPrincipalRejectedWhileGroupPolicyGrantsMember.cs` |
| `iam__s3.bucket-policy-max-keys-condition-admits-a-capped-listing-and-refuses-a-larger-one` | `5861b92` | ported | `IamS3/BucketPolicyMaxKeysConditionAdmitsACappedListingAndRefusesALargerOne.cs` |
| `iam__s3.bucket-policy-named-user-allow-and-tls-deny-round-trip` | `5861b92` | ported | `IamS3/BucketPolicyNamedUserAllowAndTlsDenyRoundTrip.cs` |
| `iam__s3.bucket-policy-principal-list-with-one-nonexistent-user-rejected-whole` | `5861b92` | ported | `IamS3/BucketPolicyPrincipalListWithOneNonexistentUserRejectedWhole.cs` |
| `iam__s3.cli-s3api-and-iam-queries-match-sdk-access-inventory` | `5861b92` | not ported | AWS CLI, which this check runs as a process |
| `iam__s3.deleted-user-principal-rewrites-to-unique-id-in-bucket-policy` | `5861b92` | ported | `IamS3/DeletedUserPrincipalRewritesToUniqueIdInBucketPolicy.cs` |
| `iam__s3.dev-profile-get-object-reports-the-owners-sse-s3-and-version-metadata` | `5861b92` | ported | `IamS3/DevProfileGetObjectReportsTheOwnersSseS3AndVersionMetadata.cs` |
| `iam__s3.get-object-version-id-denied-without-s3-get-object-version` | `5861b92` | ported | `IamS3/GetObjectVersionIdDeniedWithoutS3GetObjectVersion.cs` |
| `iam__s3.identity-explicit-deny-overrides-bucket-policy-grant-denied` | `5861b92` | ported | `IamS3/IdentityExplicitDenyOverridesBucketPolicyGrantDenied.cs` |
| `iam__s3.list-object-versions-denied-with-only-list-bucket-grant` | `5861b92` | ported | `IamS3/ListObjectVersionsDeniedWithOnlyListBucketGrant.cs` |
| `iam__s3.missing-key-no-such-key-with-list-bucket-access-denied-without` | `5861b92` | ported | `IamS3/MissingKeyNoSuchKeyWithListBucketAccessDeniedWithout.cs` |
| `iam__s3.policy-named-user-put-object-denied-outside-granted-actions` | `5861b92` | ported | `IamS3/PolicyNamedUserPutObjectDeniedOutsideGrantedActions.cs` |
| `iam__s3.policy-named-user-reads-and-lists-with-no-identity-policy` | `5861b92` | ported | `IamS3/PolicyNamedUserReadsAndListsWithNoIdentityPolicy.cs` |
| `iam__s3.presigned-get-signed-with-deleted-iam-user-key-rejected` | `4df2823` | ported | `IamS3/PresignedGetSignedWithDeletedIamUserKeyRejected.cs` |
| `iam__s3.resource-policy-alone-authorizes-a-principal-with-no-identity-policy` | `4df2823` | ported | `IamS3/ResourcePolicyAloneAuthorizesAPrincipalWithNoIdentityPolicy.cs` |
| `iam__s3.sep-policy-composition-s3-identity-or-bucket-policy-each-suffice-denied-with-neither` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |
| `iam__s3.simulate-principal-policy-resource-policy-secure-transport-deny-overrides-the-named-grant` | `5861b92` | not ported | IAM policy simulator (not implemented yet) |
| `iam__s3.unnamed-user-get-object-denied-while-policy-named-user-reads` | `5861b92` | ported | `IamS3/UnnamedUserGetObjectDeniedWhilePolicyNamedUserReads.cs` |
| `iam__s3.versioned-delete-without-s3-delete-object-version-refused-while-a-plain-delete-stacks-a-marker` | `5861b92` | ported | `IamS3/VersionedDeleteWithoutS3DeleteObjectVersionRefusedWhileAPlainDeleteStacksAMarker.cs` |

## behavioral/iam__s3__sts

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `iam__s3__sts.assumed-role-permissions-policy-requestedregion-condition-gates-put-object-by-region` | `4df2823` | ported | `IamS3Sts/AssumedRolePermissionsPolicyRequestedregionConditionGatesPutObjectByRegion.cs` |
| `iam__s3__sts.deny-unless-mfa-present-blocks-plain-session-but-allows-mfa-session` | `4df2823` | not ported | IAM MFA devices (not implemented yet) |
| `iam__s3__sts.role-session-get-object-denied-until-attached-policy-applies-and-again-after-detach` | `8105249` | ported | `IamS3Sts/RoleSessionGetObjectDeniedUntilAttachedPolicyAppliesAndAgainAfterDetach.cs` |
| `iam__s3__sts.s3-put-bucket-encryption-requires-putencryptionconfiguration-action` | `4df2823` | ported | `IamS3Sts/S3PutBucketEncryptionRequiresPutencryptionconfigurationAction.cs` |
| `iam__s3__sts.s3-sts-session-credentials-object-roundtrip` | `4df2823` | ported | `IamS3Sts/S3StsSessionCredentialsObjectRoundtrip.cs` |
| `iam__s3__sts.xsvc-iam-2-s3-role-arn-principal-authorizes-every-session` | `4df2823` | ported | `IamS3Sts/XsvcIam2S3RoleArnPrincipalAuthorizesEverySession.cs` |
| `iam__s3__sts.xsvc-iam-2-s3-same-name-user-arn-principal-does-not-admit-role-session-denied` | `4df2823` | ported | `IamS3Sts/XsvcIam2S3SameNameUserArnPrincipalDoesNotAdmitRoleSessionDenied.cs` |
| `iam__s3__sts.xsvc-iam-2-s3-session-arn-principal-admits-only-that-session-denied` | `4df2823` | ported | `IamS3Sts/XsvcIam2S3SessionArnPrincipalAdmitsOnlyThatSessionDenied.cs` |

## behavioral/iam__sqs__sts

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `iam__sqs__sts.create-queue-tag-keys-condition-rejects-an-unlisted-key` | `5861b92` | ported | `IamSqsSts/CreateQueueTagKeysConditionRejectsAnUnlistedKey.cs` |
| `iam__sqs__sts.get-queue-url-by-name-denied-to-a-send-only-role-while-a-granted-twin-resolves` | `763441b` | ported | `IamSqsSts/GetQueueUrlByNameDeniedToASendOnlyRoleWhileAGrantedTwinResolves.cs` |
| `iam__sqs__sts.list-queues-granted-only-by-queue-policy-denied` | `5861b92` | ported | `IamSqsSts/ListQueuesGrantedOnlyByQueuePolicyDenied.cs` |
| `iam__sqs__sts.list-queues-identity-grant-scoped-to-a-queue-arn-denied` | `5861b92` | ported | `IamSqsSts/ListQueuesIdentityGrantScopedToAQueueArnDenied.cs` |
| `iam__sqs__sts.overly-permissive-get-queue-attributes-without-permission-denied` | `4df2823` | ported | `IamSqsSts/OverlyPermissiveGetQueueAttributesWithoutPermissionDenied.cs` |
| `iam__sqs__sts.queue-policy-naming-one-role-session-admits-it-and-a-sibling-session-rejected` | `8105249` | ported | `IamSqsSts/QueuePolicyNamingOneRoleSessionAdmitsItAndASiblingSessionRejected.cs` |
| `iam__sqs__sts.queue-policy-source-identity-condition-admits-chained-session-and-session-without-one-rejected` | `8105249` | ported | `IamSqsSts/QueuePolicySourceIdentityConditionAdmitsChainedSessionAndSessionWithoutOneRejected.cs` |
| `iam__sqs__sts.start-message-move-task-requires-composite-source-and-destination-permissions` | `4df2823` | ported | `IamSqsSts/StartMessageMoveTaskRequiresCompositeSourceAndDestinationPermissions.cs` |

## behavioral/iam__sns

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `iam__sns.xsvc-iam-2-sns-identity-policy-only-authorizes-publish` | `4df2823` | ported | `IamSns/XsvcIam2SnsIdentityPolicyOnlyAuthorizesPublish.cs` |
| `iam__sns.xsvc-iam-2-sns-publish-denied-with-neither-grant` | `4df2823` | ported | `IamSns/XsvcIam2SnsPublishDeniedWithNeitherGrant.cs` |
| `iam__sns.xsvc-iam-2-sns-topic-policy-deny-beats-identity-allow-denied` | `4df2823` | ported | `IamSns/XsvcIam2SnsTopicPolicyDenyBeatsIdentityAllowDenied.cs` |
| `iam__sns.xsvc-iam-2-sns-topic-policy-only-authorizes-publish` | `4df2823` | ported | `IamSns/XsvcIam2SnsTopicPolicyOnlyAuthorizesPublish.cs` |

## behavioral/iam__sqs

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `iam__sqs.sep-policy-composition-sqs-identity-or-queue-policy-each-suffice-denied-with-neither` | `4df2823` | not ported | IAM policy simulator (not implemented yet) |

## behavioral/dynamodb__iam__sts

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `dynamodb__iam__sts.batch-get-spanning-an-ungranted-table-denied-whole` | `5861b92` | ported | `DynamoDbIamSts/BatchGetSpanningAnUngrantedTableDeniedWhole.cs` |
| `dynamodb__iam__sts.create-table-request-tag-condition-untagged-create-denied` | `f50b34c` | ported | `DynamoDbIamSts/CreateTableRequestTagConditionUntaggedCreateDenied.cs` |
| `dynamodb__iam__sts.create-table-request-tag-explicit-deny-rejected` | `f50b34c` | ported | `DynamoDbIamSts/CreateTableRequestTagExplicitDenyRejected.cs` |
| `dynamodb__iam__sts.ddb-rbp-deleted-iam-user-principal-is-served-as-its-unique-id` | `5861b92` | ported | `DynamoDbIamSts/DdbRbpDeletedIamUserPrincipalIsServedAsItsUniqueId.cs` |
| `dynamodb__iam__sts.ddb-rbp-replacing-the-resource-policy-drops-the-grant-it-omits-read-denied` | `5861b92` | ported | `DynamoDbIamSts/DdbRbpReplacingTheResourcePolicyDropsTheGrantItOmitsReadDenied.cs` |
| `dynamodb__iam__sts.ddb-rbp-resource-policy-deny-overrides-identity-allow-read-denied` | `5861b92` | ported | `DynamoDbIamSts/DdbRbpResourcePolicyDenyOverridesIdentityAllowReadDenied.cs` |
| `dynamodb__iam__sts.ddb-rbp-resource-policy-only-grant-is-action-scoped-write-denied` | `5861b92` | ported | `DynamoDbIamSts/DdbRbpResourcePolicyOnlyGrantIsActionScopedWriteDenied.cs` |
| `dynamodb__iam__sts.execute-statement-partiql-select-index-qualified-scoped-to-index-arn-denied` | `4df2823` | ported | `DynamoDbIamSts/ExecuteStatementPartiqlSelectIndexQualifiedScopedToIndexArnDenied.cs` |
| `dynamodb__iam__sts.execute-statement-partiql-verb-actions-scoped-to-table-arn-denied` | `4df2823` | ported | `DynamoDbIamSts/ExecuteStatementPartiqlVerbActionsScopedToTableArnDenied.cs` |
| `dynamodb__iam__sts.execute-statement-select-full-table-scan-denied-keyed-select-allowed` | `4df2823` | ported | `DynamoDbIamSts/ExecuteStatementSelectFullTableScanDeniedKeyedSelectAllowed.cs` |
| `dynamodb__iam__sts.malformed-access-key-rejected-consistently` | `4df2823` | not ported | IAM account aliases and settings (not implemented yet) |
| `dynamodb__iam__sts.put-item-return-consumed-capacity-condition-deny-rejected` | `f50b34c` | ported | `DynamoDbIamSts/PutItemReturnConsumedCapacityConditionDenyRejected.cs` |
| `dynamodb__iam__sts.resource-tag-condition-admits-only-the-matching-table-put-denied` | `f50b34c` | ported | `DynamoDbIamSts/ResourceTagConditionAdmitsOnlyTheMatchingTablePutDenied.cs` |
| `dynamodb__iam__sts.search-vectors-table-read-role-denied-index-arn-grant-allowed` | `4df2823` | ported | `DynamoDbIamSts/SearchVectorsTableReadRoleDeniedIndexArnGrantAllowed.cs` |
| `dynamodb__iam__sts.table-arn-read-grant-does-not-reach-its-gsi-denied` | `5861b92` | ported | `DynamoDbIamSts/TableArnReadGrantDoesNotReachItsGsiDenied.cs` |
| `dynamodb__iam__sts.table-scoped-read-only-role-write-denied` | `5861b92` | ported | `DynamoDbIamSts/TableScopedReadOnlyRoleWriteDenied.cs` |
| `dynamodb__iam__sts.xsvc-dynamodb-2-attributes-select-specific-full-item-read-denied` | `4df2823` | ported | `DynamoDbIamSts/XsvcDynamodb2AttributesSelectSpecificFullItemReadDenied.cs` |
| `dynamodb__iam__sts.xsvc-dynamodb-2-explicit-deny-beats-identity-and-resource-policy-allow` | `4df2823` | ported | `DynamoDbIamSts/XsvcDynamodb2ExplicitDenyBeatsIdentityAndResourcePolicyAllow.cs` |
| `dynamodb__iam__sts.xsvc-dynamodb-2-leading-keys-principal-tag-variable-cross-tenant-denied` | `4df2823` | ported | `DynamoDbIamSts/XsvcDynamodb2LeadingKeysPrincipalTagVariableCrossTenantDenied.cs` |
| `dynamodb__iam__sts.xsvc-dynamodb-2-leading-keys-scan-unguarded-leaks-guarded-denied` | `4df2823` | ported | `DynamoDbIamSts/XsvcDynamodb2LeadingKeysScanUnguardedLeaksGuardedDenied.cs` |
| `dynamodb__iam__sts.xsvc-dynamodb-2-leading-keys-session-policy-other-partition-denied` | `4df2823` | ported | `DynamoDbIamSts/XsvcDynamodb2LeadingKeysSessionPolicyOtherPartitionDenied.cs` |
| `dynamodb__iam__sts.xsvc-dynamodb-partiql-insert-scoped-to-execute-transaction-denied` | `4df2823` | ported | `DynamoDbIamSts/XsvcDynamodbPartiqlInsertScopedToExecuteTransactionDenied.cs` |

## behavioral/dynamodb__dynamodbstreams__iam__sts

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `dynamodb__dynamodbstreams__iam__sts.stream-resource-policy-alone-lets-a-role-read-change-records` | `f50b34c` | ported | `DynamoDbDynamoDbStreamsIamSts/StreamResourcePolicyAloneLetsARoleReadChangeRecords.cs` |
| `dynamodb__dynamodbstreams__iam__sts.stream-resource-policy-without-get-records-read-denied` | `f50b34c` | ported | `DynamoDbDynamoDbStreamsIamSts/StreamResourcePolicyWithoutGetRecordsReadDenied.cs` |

## behavioral/events__iam__sqs__sts

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `events__iam__sqs__sts.put-events-to-the-default-bus-denied-until-the-identity-policy-names-it` | `f50b34c` | ported | `EventsIamSqsSts/PutEventsToTheDefaultBusDeniedUntilTheIdentityPolicyNamesIt.cs` |

## behavioral/events__sts

| Check | Last changed | Status | Port or reason |
|---|---|---|---|
| `events__sts.session-policy-without-disable-rule-is-denied-and-describe-rule-keeps-state` | `f50b34c` | ported | `EventsSts/SessionPolicyWithoutDisableRuleIsDeniedAndDescribeRuleKeepsState.cs` |
