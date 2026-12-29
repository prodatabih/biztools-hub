using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BizTools.Modules.Kamate.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialKamate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "kamate");

            migrationBuilder.CreateTable(
                name: "interest_cases",
                schema: "kamate",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CaseNumber = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Title = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    PartnerId = table.Column<Guid>(type: "uuid", nullable: true),
                    PartnerName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    PartnerJib = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    PartnerAddress = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Currency = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    CalculationDate = table.Column<DateOnly>(type: "date", nullable: false),
                    RateType = table.Column<int>(type: "integer", nullable: false),
                    CustomAnnualRatePct = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: true),
                    Method = table.Column<int>(type: "integer", nullable: false),
                    DayCount = table.Column<int>(type: "integer", nullable: false),
                    AllocationOrder = table.Column<int>(type: "integer", nullable: false),
                    CapInterestAtPrincipal = table.Column<bool>(type: "boolean", nullable: false),
                    Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_interest_cases", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "loan_plans",
                schema: "kamate",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    BankPartnerId = table.Column<Guid>(type: "uuid", nullable: true),
                    BankName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Currency = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    DisbursementDate = table.Column<DateOnly>(type: "date", nullable: false),
                    FirstPaymentDate = table.Column<DateOnly>(type: "date", nullable: true),
                    PrincipalAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    TermMonths = table.Column<int>(type: "integer", nullable: false),
                    NominalAnnualRatePct = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    BankQuotedEksPct = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: true),
                    RepaymentType = table.Column<int>(type: "integer", nullable: false),
                    ProcessingFeePct = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    ProcessingFeeFixed = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    ProcessingFeeHandling = table.Column<int>(type: "integer", nullable: false),
                    MonthlyAccountFee = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    UpfrontOtherCosts = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    InsuranceUpfront = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    InsuranceMonthly = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    InsuranceAnnual = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    GracePeriodMonths = table.Column<int>(type: "integer", nullable: false),
                    GraceMode = table.Column<int>(type: "integer", nullable: false),
                    IntercalaryDays = table.Column<int>(type: "integer", nullable: false),
                    IsApprovedActive = table.Column<bool>(type: "boolean", nullable: false),
                    Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_loan_plans", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "interest_expenses",
                schema: "kamate",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    InterestCaseId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExpenseDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_interest_expenses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_interest_expenses_interest_cases_InterestCaseId",
                        column: x => x.InterestCaseId,
                        principalSchema: "kamate",
                        principalTable: "interest_cases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "interest_invoices",
                schema: "kamate",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    InterestCaseId = table.Column<Guid>(type: "uuid", nullable: false),
                    InvoiceNumber = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    IssueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    SourceModule = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    SourceDocumentId = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_interest_invoices", x => x.Id);
                    table.ForeignKey(
                        name: "FK_interest_invoices_interest_cases_InterestCaseId",
                        column: x => x.InterestCaseId,
                        principalSchema: "kamate",
                        principalTable: "interest_cases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "interest_payments",
                schema: "kamate",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    InterestCaseId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReferenceNumber = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    PaymentDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    LinkedInvoiceId = table.Column<Guid>(type: "uuid", nullable: true),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    SourceModule = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    SourceDocumentId = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_interest_payments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_interest_payments_interest_cases_InterestCaseId",
                        column: x => x.InterestCaseId,
                        principalSchema: "kamate",
                        principalTable: "interest_cases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "loan_extra_payments",
                schema: "kamate",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    LoanPlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    MonthNumber = table.Column<int>(type: "integer", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    FeePct = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    Effect = table.Column<int>(type: "integer", nullable: false),
                    Description = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_loan_extra_payments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_loan_extra_payments_loan_plans_LoanPlanId",
                        column: x => x.LoanPlanId,
                        principalSchema: "kamate",
                        principalTable: "loan_plans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "loan_rate_phases",
                schema: "kamate",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    LoanPlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    FromMonth = table.Column<int>(type: "integer", nullable: false),
                    AnnualRatePct = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    Description = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_loan_rate_phases", x => x.Id);
                    table.ForeignKey(
                        name: "FK_loan_rate_phases_loan_plans_LoanPlanId",
                        column: x => x.LoanPlanId,
                        principalSchema: "kamate",
                        principalTable: "loan_plans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_interest_cases_TenantId_CaseNumber",
                schema: "kamate",
                table: "interest_cases",
                columns: new[] { "TenantId", "CaseNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_interest_cases_TenantId_PartnerId",
                schema: "kamate",
                table: "interest_cases",
                columns: new[] { "TenantId", "PartnerId" });

            migrationBuilder.CreateIndex(
                name: "IX_interest_expenses_InterestCaseId",
                schema: "kamate",
                table: "interest_expenses",
                column: "InterestCaseId");

            migrationBuilder.CreateIndex(
                name: "IX_interest_expenses_TenantId_InterestCaseId",
                schema: "kamate",
                table: "interest_expenses",
                columns: new[] { "TenantId", "InterestCaseId" });

            migrationBuilder.CreateIndex(
                name: "IX_interest_invoices_InterestCaseId",
                schema: "kamate",
                table: "interest_invoices",
                column: "InterestCaseId");

            migrationBuilder.CreateIndex(
                name: "IX_interest_invoices_TenantId_InterestCaseId",
                schema: "kamate",
                table: "interest_invoices",
                columns: new[] { "TenantId", "InterestCaseId" });

            migrationBuilder.CreateIndex(
                name: "IX_interest_invoices_TenantId_InterestCaseId_SourceModule_Sour~",
                schema: "kamate",
                table: "interest_invoices",
                columns: new[] { "TenantId", "InterestCaseId", "SourceModule", "SourceDocumentId" },
                unique: true,
                filter: "\"SourceModule\" IS NOT NULL AND \"SourceDocumentId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_interest_payments_InterestCaseId",
                schema: "kamate",
                table: "interest_payments",
                column: "InterestCaseId");

            migrationBuilder.CreateIndex(
                name: "IX_interest_payments_TenantId_InterestCaseId",
                schema: "kamate",
                table: "interest_payments",
                columns: new[] { "TenantId", "InterestCaseId" });

            migrationBuilder.CreateIndex(
                name: "IX_interest_payments_TenantId_InterestCaseId_SourceModule_Sour~",
                schema: "kamate",
                table: "interest_payments",
                columns: new[] { "TenantId", "InterestCaseId", "SourceModule", "SourceDocumentId" },
                unique: true,
                filter: "\"SourceModule\" IS NOT NULL AND \"SourceDocumentId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_loan_extra_payments_LoanPlanId",
                schema: "kamate",
                table: "loan_extra_payments",
                column: "LoanPlanId");

            migrationBuilder.CreateIndex(
                name: "IX_loan_extra_payments_TenantId_LoanPlanId",
                schema: "kamate",
                table: "loan_extra_payments",
                columns: new[] { "TenantId", "LoanPlanId" });

            migrationBuilder.CreateIndex(
                name: "IX_loan_plans_TenantId",
                schema: "kamate",
                table: "loan_plans",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_loan_rate_phases_LoanPlanId",
                schema: "kamate",
                table: "loan_rate_phases",
                column: "LoanPlanId");

            migrationBuilder.CreateIndex(
                name: "IX_loan_rate_phases_TenantId_LoanPlanId",
                schema: "kamate",
                table: "loan_rate_phases",
                columns: new[] { "TenantId", "LoanPlanId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "interest_expenses",
                schema: "kamate");

            migrationBuilder.DropTable(
                name: "interest_invoices",
                schema: "kamate");

            migrationBuilder.DropTable(
                name: "interest_payments",
                schema: "kamate");

            migrationBuilder.DropTable(
                name: "loan_extra_payments",
                schema: "kamate");

            migrationBuilder.DropTable(
                name: "loan_rate_phases",
                schema: "kamate");

            migrationBuilder.DropTable(
                name: "interest_cases",
                schema: "kamate");

            migrationBuilder.DropTable(
                name: "loan_plans",
                schema: "kamate");
        }
    }
}
