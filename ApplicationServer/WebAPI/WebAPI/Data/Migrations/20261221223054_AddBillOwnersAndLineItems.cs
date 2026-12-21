using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace WebAPI.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddBillOwnersAndLineItems : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The four ownerless demo bills go. Any other bill has no owner either, so adding the required
            // columns below fails (no placeholder defaults) and the whole migration rolls back.
            migrationBuilder.DeleteData(
                table: "bills",
                keyColumn: "id",
                keyValue: 1);

            migrationBuilder.DeleteData(
                table: "bills",
                keyColumn: "id",
                keyValue: 2);

            migrationBuilder.DeleteData(
                table: "bills",
                keyColumn: "id",
                keyValue: 3);

            migrationBuilder.DeleteData(
                table: "bills",
                keyColumn: "id",
                keyValue: 4);

            migrationBuilder.AddColumn<string>(
                name: "file_name",
                table: "bills",
                type: "text",
                nullable: false);

            migrationBuilder.AddColumn<string>(
                name: "file_type",
                table: "bills",
                type: "text",
                nullable: false);

            migrationBuilder.AddColumn<Guid>(
                name: "owner_id",
                table: "bills",
                type: "uuid",
                nullable: false);

            migrationBuilder.CreateTable(
                name: "bill_line_items",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    bill_id = table.Column<int>(type: "integer", nullable: false),
                    description = table.Column<string>(type: "text", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bill_line_items", x => x.id);
                    table.CheckConstraint("ck_bill_line_items_amount", "amount > 0");
                    table.ForeignKey(
                        name: "fk_bill_line_items_bills_bill_id",
                        column: x => x.bill_id,
                        principalTable: "bills",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_bills_owner_id",
                table: "bills",
                column: "owner_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_bills_file_type",
                table: "bills",
                sql: "file_type IN ('application/pdf', 'image/jpeg', 'image/png')");

            migrationBuilder.CreateIndex(
                name: "ix_bill_line_items_bill_id",
                table: "bill_line_items",
                column: "bill_id");

            migrationBuilder.AddForeignKey(
                name: "fk_bills_asp_net_users_owner_id",
                table: "bills",
                column: "owner_id",
                principalTable: "asp_net_users",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_bills_asp_net_users_owner_id",
                table: "bills");

            migrationBuilder.DropTable(
                name: "bill_line_items");

            migrationBuilder.DropIndex(
                name: "ix_bills_owner_id",
                table: "bills");

            migrationBuilder.DropCheckConstraint(
                name: "ck_bills_file_type",
                table: "bills");

            migrationBuilder.DropColumn(
                name: "file_name",
                table: "bills");

            migrationBuilder.DropColumn(
                name: "file_type",
                table: "bills");

            migrationBuilder.DropColumn(
                name: "owner_id",
                table: "bills");

            migrationBuilder.InsertData(
                table: "bills",
                columns: new[] { "id", "billed_amount", "created_at", "description", "provider_name", "saved_amount", "service_date", "status" },
                values: new object[,]
                {
                    { 1, 1840.00m, new DateTimeOffset(new DateTime(2026, 11, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "MRI, left knee", "Northgate Imaging", 612.50m, new DateOnly(2026, 10, 2), "negotiating" },
                    { 2, 3275.40m, new DateTimeOffset(new DateTime(2026, 11, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Emergency room visit", "Lakeside Medical Center", 1210.00m, new DateOnly(2026, 9, 14), "resolved" },
                    { 3, 420.00m, new DateTimeOffset(new DateTime(2026, 11, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Annual physical and lab work", "Brookfield Family Clinic", null, new DateOnly(2026, 11, 5), "uploaded" },
                    { 4, 685.00m, new DateTimeOffset(new DateTime(2026, 11, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Urgent care visit, sprained wrist", "Summit Urgent Care", null, new DateOnly(2026, 10, 21), "reviewing" }
                });
        }
    }
}
