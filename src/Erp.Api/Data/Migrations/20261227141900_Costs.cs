using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Erp.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class Costs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Items_Departments_DepartmentId",
                table: "Items");

            migrationBuilder.AddColumn<DateOnly>(
                name: "PlannedCostOn",
                table: "Jobs",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "LeftOn",
                table: "Employees",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Type",
                table: "Departments",
                type: "text",
                nullable: false,
                defaultValue: "Production");

            // A factory that is already using the ERP gets the usual support and management departments. It can change or delete them.
            migrationBuilder.Sql("""
                INSERT INTO "Departments" ("Code", "Name", "NameEn", "Type")
                SELECT v.* FROM (VALUES ('WARE', 'Depo', 'Warehouse', 'Support'), ('QUAL', 'Kalite', 'Quality', 'Support'), ('MAINT', 'Bakım', 'Maintenance', 'Support'), ('PLAN', 'Planlama', 'Planning', 'Support'),
                    ('PURCH', 'Satın Alma', 'Purchasing', 'Support'), ('SALES', 'Satış', 'Sales', 'Management'), ('FIN', 'Finans', 'Finance', 'Management'), ('HR', 'İnsan Kaynakları', 'Human resources', 'Management'), ('MGMT', 'Genel Yönetim', 'General management', 'Management')) v
                WHERE EXISTS (SELECT 1 FROM "Settings") ON CONFLICT ("Code") DO NOTHING
                """);

            migrationBuilder.AddColumn<bool>(
                name: "NotExpense",
                table: "Bills",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "CostEntries",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    DepartmentId = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<string>(type: "text", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    BillId = table.Column<int>(type: "integer", nullable: true),
                    Note = table.Column<string>(type: "text", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CostEntries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CostEntries_Bills_BillId",
                        column: x => x.BillId,
                        principalTable: "Bills",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CostEntries_Departments_DepartmentId",
                        column: x => x.DepartmentId,
                        principalTable: "Departments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CostShares",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    FromDepartmentId = table.Column<int>(type: "integer", nullable: false),
                    ToDepartmentId = table.Column<int>(type: "integer", nullable: false),
                    Pct = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    ValidTo = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CostShares", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CostShares_Departments_FromDepartmentId",
                        column: x => x.FromDepartmentId,
                        principalTable: "Departments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CostShares_Departments_ToDepartmentId",
                        column: x => x.ToDepartmentId,
                        principalTable: "Departments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "JobPart",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    JobId = table.Column<int>(type: "integer", nullable: false),
                    ItemId = table.Column<int>(type: "integer", nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    CostTry = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Note = table.Column<string>(type: "text", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobPart", x => x.Id);
                    table.ForeignKey(
                        name: "FK_JobPart_Items_ItemId",
                        column: x => x.ItemId,
                        principalTable: "Items",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_JobPart_Jobs_JobId",
                        column: x => x.JobId,
                        principalTable: "Jobs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "JobPlanLine",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    JobId = table.Column<int>(type: "integer", nullable: false),
                    ItemId = table.Column<int>(type: "integer", nullable: true),
                    WorkCenterId = table.Column<int>(type: "integer", nullable: true),
                    Quantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    MaterialTry = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    LabourTry = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    MachineTry = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    SubcontractTry = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    OverheadTry = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobPlanLine", x => x.Id);
                    table.ForeignKey(
                        name: "FK_JobPlanLine_Items_ItemId",
                        column: x => x.ItemId,
                        principalTable: "Items",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_JobPlanLine_Jobs_JobId",
                        column: x => x.JobId,
                        principalTable: "Jobs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_JobPlanLine_WorkCenters_WorkCenterId",
                        column: x => x.WorkCenterId,
                        principalTable: "WorkCenters",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OverheadRates",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    DepartmentId = table.Column<int>(type: "integer", nullable: false),
                    PerHourTry = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    ValidTo = table.Column<DateOnly>(type: "date", nullable: true),
                    ApprovedBy = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OverheadRates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OverheadRates_Departments_DepartmentId",
                        column: x => x.DepartmentId,
                        principalTable: "Departments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CostEntries_BillId",
                table: "CostEntries",
                column: "BillId");

            migrationBuilder.CreateIndex(
                name: "IX_CostEntries_Date",
                table: "CostEntries",
                column: "Date");

            migrationBuilder.CreateIndex(
                name: "IX_CostEntries_DepartmentId",
                table: "CostEntries",
                column: "DepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_CostShares_FromDepartmentId",
                table: "CostShares",
                column: "FromDepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_CostShares_ToDepartmentId",
                table: "CostShares",
                column: "ToDepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_JobPart_ItemId",
                table: "JobPart",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_JobPart_JobId",
                table: "JobPart",
                column: "JobId");

            migrationBuilder.CreateIndex(
                name: "IX_JobPlanLine_ItemId",
                table: "JobPlanLine",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_JobPlanLine_JobId",
                table: "JobPlanLine",
                column: "JobId");

            migrationBuilder.CreateIndex(
                name: "IX_JobPlanLine_WorkCenterId",
                table: "JobPlanLine",
                column: "WorkCenterId");

            migrationBuilder.CreateIndex(
                name: "IX_OverheadRates_DepartmentId",
                table: "OverheadRates",
                column: "DepartmentId");

            migrationBuilder.AddForeignKey(
                name: "FK_Items_Departments_DepartmentId",
                table: "Items",
                column: "DepartmentId",
                principalTable: "Departments",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Items_Departments_DepartmentId",
                table: "Items");

            migrationBuilder.DropTable(
                name: "CostEntries");

            migrationBuilder.DropTable(
                name: "CostShares");

            migrationBuilder.DropTable(
                name: "JobPart");

            migrationBuilder.DropTable(
                name: "JobPlanLine");

            migrationBuilder.DropTable(
                name: "OverheadRates");

            migrationBuilder.DropColumn(
                name: "PlannedCostOn",
                table: "Jobs");

            migrationBuilder.DropColumn(
                name: "LeftOn",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "Type",
                table: "Departments");

            migrationBuilder.DropColumn(
                name: "NotExpense",
                table: "Bills");

            migrationBuilder.AddForeignKey(
                name: "FK_Items_Departments_DepartmentId",
                table: "Items",
                column: "DepartmentId",
                principalTable: "Departments",
                principalColumn: "Id");
        }
    }
}
