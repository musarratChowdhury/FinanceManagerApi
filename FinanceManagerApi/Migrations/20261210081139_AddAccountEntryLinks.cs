using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinanceManagerApi.Migrations
{
    /// <inheritdoc />
    public partial class AddAccountEntryLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "AccountEntryId",
                table: "Incomes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Version",
                table: "FinancialAccounts",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "AccountEntryId",
                table: "Expenses",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Incomes_AccountEntryId",
                table: "Incomes",
                column: "AccountEntryId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Expenses_AccountEntryId",
                table: "Expenses",
                column: "AccountEntryId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Expenses_AccountEntries_AccountEntryId",
                table: "Expenses",
                column: "AccountEntryId",
                principalTable: "AccountEntries",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Incomes_AccountEntries_AccountEntryId",
                table: "Incomes",
                column: "AccountEntryId",
                principalTable: "AccountEntries",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Expenses_AccountEntries_AccountEntryId",
                table: "Expenses");

            migrationBuilder.DropForeignKey(
                name: "FK_Incomes_AccountEntries_AccountEntryId",
                table: "Incomes");

            migrationBuilder.DropIndex(
                name: "IX_Incomes_AccountEntryId",
                table: "Incomes");

            migrationBuilder.DropIndex(
                name: "IX_Expenses_AccountEntryId",
                table: "Expenses");

            migrationBuilder.DropColumn(
                name: "AccountEntryId",
                table: "Incomes");

            migrationBuilder.DropColumn(
                name: "Version",
                table: "FinancialAccounts");

            migrationBuilder.DropColumn(
                name: "AccountEntryId",
                table: "Expenses");
        }
    }
}
