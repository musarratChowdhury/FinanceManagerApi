using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinanceManagerApi.Migrations
{
    /// <inheritdoc />
    public partial class LinkAccountRowsToFinancialAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "FinancialAccountId",
                table: "Incomes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "FinancialAccountId",
                table: "Expenses",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Incomes_FinancialAccountId",
                table: "Incomes",
                column: "FinancialAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_Expenses_FinancialAccountId",
                table: "Expenses",
                column: "FinancialAccountId");

            migrationBuilder.AddForeignKey(
                name: "FK_Expenses_FinancialAccounts_FinancialAccountId",
                table: "Expenses",
                column: "FinancialAccountId",
                principalTable: "FinancialAccounts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Incomes_FinancialAccounts_FinancialAccountId",
                table: "Incomes",
                column: "FinancialAccountId",
                principalTable: "FinancialAccounts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Expenses_FinancialAccounts_FinancialAccountId",
                table: "Expenses");

            migrationBuilder.DropForeignKey(
                name: "FK_Incomes_FinancialAccounts_FinancialAccountId",
                table: "Incomes");

            migrationBuilder.DropIndex(
                name: "IX_Incomes_FinancialAccountId",
                table: "Incomes");

            migrationBuilder.DropIndex(
                name: "IX_Expenses_FinancialAccountId",
                table: "Expenses");

            migrationBuilder.DropColumn(
                name: "FinancialAccountId",
                table: "Incomes");

            migrationBuilder.DropColumn(
                name: "FinancialAccountId",
                table: "Expenses");
        }
    }
}
