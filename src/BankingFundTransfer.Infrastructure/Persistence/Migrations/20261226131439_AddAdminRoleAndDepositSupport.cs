using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BankingFundTransfer.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAdminRoleAndDepositSupport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Transactions_SourceRule",
                table: "Transactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Transactions_TransactionType",
                table: "Transactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Idempotency_StatusCodes",
                table: "IdempotencyRequests");

            migrationBuilder.AddColumn<string>(
                name: "DepositChannel",
                table: "Transactions",
                type: "varchar(30)",
                maxLength: 30,
                nullable: true,
                collation: "utf8mb4_0900_ai_ci")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "ExternalReference",
                table: "Transactions",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true,
                collation: "utf8mb4_0900_ai_ci")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<ulong>(
                name: "InitiatedByCustomerId",
                table: "Transactions",
                type: "bigint unsigned",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OperationType",
                table: "IdempotencyRequests",
                type: "varchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "TRANSFER",
                collation: "utf8mb4_0900_ai_ci")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "Role",
                table: "Customers",
                type: "varchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "CUSTOMER",
                collation: "utf8mb4_0900_ai_ci")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_InitiatedByCustomerId",
                table: "Transactions",
                column: "InitiatedByCustomerId");

            migrationBuilder.CreateIndex(
                name: "UX_Transactions_DepositChannel_ExternalRef",
                table: "Transactions",
                columns: new[] { "DepositChannel", "ExternalReference" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Transactions_DepositChannel",
                table: "Transactions",
                sql: "`DepositChannel` IS NULL OR `DepositChannel` IN ('CASH','BANK_TRANSFER','CHEQUE','WIRE','ADMIN_ADJUSTMENT')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Transactions_DepositFields",
                table: "Transactions",
                sql: "(`TransactionType` = 'DEPOSIT' AND `DepositChannel` IS NOT NULL AND `ExternalReference` IS NOT NULL AND `InitiatedByCustomerId` IS NOT NULL) OR (`TransactionType` <> 'DEPOSIT' AND `DepositChannel` IS NULL AND `ExternalReference` IS NULL AND `InitiatedByCustomerId` IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Transactions_SourceRule",
                table: "Transactions",
                sql: "(`TransactionType` = 'TRANSFER' AND `SourceAccountId` IS NOT NULL AND `SourceAccountId` <> `DestinationAccountId`) OR (`TransactionType` = 'OPENING_BALANCE' AND `SourceAccountId` IS NULL AND `Status` = 'COMPLETED') OR (`TransactionType` = 'DEPOSIT' AND `SourceAccountId` IS NULL AND `Status` = 'COMPLETED')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Transactions_TransactionType",
                table: "Transactions",
                sql: "`TransactionType` IN ('TRANSFER','OPENING_BALANCE','DEPOSIT')");

            migrationBuilder.CreateIndex(
                name: "UX_IdempotencyRequests_Customer_Op_Key",
                table: "IdempotencyRequests",
                columns: new[] { "CustomerId", "OperationType", "IdempotencyKey" },
                unique: true);

            // Drop the old index ONLY after creating UX_IdempotencyRequests_Customer_Op_Key so
            // MySQL InnoDB keeps a leftmost-prefix index supporting FK_IdempotencyRequests_Customers_CustomerId.
            migrationBuilder.DropIndex(
                name: "UX_IdempotencyRequests_Customer_Key",
                table: "IdempotencyRequests");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Idempotency_OperationType",
                table: "IdempotencyRequests",
                sql: "`OperationType` IN ('TRANSFER','DEPOSIT')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Idempotency_StatusCodes",
                table: "IdempotencyRequests",
                sql: "(`Status` = 'PROCESSING') OR (`Status` = 'COMPLETED' AND `ResponseStatusCode` = 201 AND `TransactionId` IS NOT NULL) OR (`Status` = 'FAILED' AND `ResponseStatusCode` IN (404, 409, 422))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Customers_Role",
                table: "Customers",
                sql: "`Role` IN ('CUSTOMER','ADMIN')");

            migrationBuilder.AddForeignKey(
                name: "FK_Transactions_Customers_InitiatedByCustomerId",
                table: "Transactions",
                column: "InitiatedByCustomerId",
                principalTable: "Customers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Transactions_Customers_InitiatedByCustomerId",
                table: "Transactions");

            migrationBuilder.DropIndex(
                name: "IX_Transactions_InitiatedByCustomerId",
                table: "Transactions");

            migrationBuilder.DropIndex(
                name: "UX_Transactions_DepositChannel_ExternalRef",
                table: "Transactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Transactions_DepositChannel",
                table: "Transactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Transactions_DepositFields",
                table: "Transactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Transactions_SourceRule",
                table: "Transactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Transactions_TransactionType",
                table: "Transactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Idempotency_OperationType",
                table: "IdempotencyRequests");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Idempotency_StatusCodes",
                table: "IdempotencyRequests");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Customers_Role",
                table: "Customers");

            migrationBuilder.CreateIndex(
                name: "UX_IdempotencyRequests_Customer_Key",
                table: "IdempotencyRequests",
                columns: new[] { "CustomerId", "IdempotencyKey" },
                unique: true);

            // Drop the composite index ONLY after restoring UX_IdempotencyRequests_Customer_Key so
            // MySQL InnoDB keeps a leftmost-prefix index supporting FK_IdempotencyRequests_Customers_CustomerId.
            migrationBuilder.DropIndex(
                name: "UX_IdempotencyRequests_Customer_Op_Key",
                table: "IdempotencyRequests");

            migrationBuilder.DropColumn(
                name: "DepositChannel",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "ExternalReference",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "InitiatedByCustomerId",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "OperationType",
                table: "IdempotencyRequests");

            migrationBuilder.DropColumn(
                name: "Role",
                table: "Customers");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Transactions_SourceRule",
                table: "Transactions",
                sql: "(`TransactionType` = 'TRANSFER' AND `SourceAccountId` IS NOT NULL AND `SourceAccountId` <> `DestinationAccountId`) OR (`TransactionType` = 'OPENING_BALANCE' AND `SourceAccountId` IS NULL AND `Status` = 'COMPLETED')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Transactions_TransactionType",
                table: "Transactions",
                sql: "`TransactionType` IN ('TRANSFER','OPENING_BALANCE')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Idempotency_StatusCodes",
                table: "IdempotencyRequests",
                sql: "(`Status` = 'PROCESSING') OR (`Status` = 'COMPLETED' AND `ResponseStatusCode` = 201 AND `TransactionId` IS NOT NULL) OR (`Status` = 'FAILED' AND `ResponseStatusCode` IN (404, 422))");
        }
    }
}
