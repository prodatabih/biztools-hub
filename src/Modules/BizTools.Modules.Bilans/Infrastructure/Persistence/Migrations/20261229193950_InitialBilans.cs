using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BizTools.Modules.Bilans.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialBilans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "bilans");

            migrationBuilder.CreateTable(
                name: "accounting_policies",
                schema: "bilans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    FiscalYear = table.Column<int>(type: "integer", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    FileName = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: true),
                    RawText = table.Column<string>(type: "text", nullable: false),
                    ExtractedRulesJson = table.Column<string>(type: "text", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ApprovedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ApprovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_accounting_policies", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "budget_versions",
                schema: "bilans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    FiscalYear = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    VersionType = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ApprovedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ApprovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_budget_versions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "controlling_dimensions",
                schema: "bilans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    DimensionType = table.Column<int>(type: "integer", nullable: false),
                    Code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Headcount = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: true),
                    IsOverheadCenter = table.Column<bool>(type: "boolean", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_controlling_dimensions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "fiscal_periods",
                schema: "bilans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    Year = table.Column<int>(type: "integer", nullable: false),
                    Month = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    LockedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    LockedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_fiscal_periods", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "import_templates",
                schema: "bilans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: true),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    ErpName = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    SourceType = table.Column<int>(type: "integer", nullable: false),
                    ColumnMappingJson = table.Column<string>(type: "text", nullable: false),
                    Delimiter = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false),
                    HasHeaderRow = table.Column<bool>(type: "boolean", nullable: false),
                    DecimalSeparator = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_import_templates", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "kpi_threshold_configs",
                schema: "bilans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    MetricKey = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    HigherIsBetter = table.Column<bool>(type: "boolean", nullable: false),
                    GreenThreshold = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    YellowThreshold = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_kpi_threshold_configs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "management_pnl_rules",
                schema: "bilans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CategoryCode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    CategoryLabel = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    AccountPrefix = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_management_pnl_rules", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "overhead_allocation_rules",
                schema: "bilans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    SourceCostCenter = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    SourceAccountPrefixes = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Method = table.Column<int>(type: "integer", nullable: false),
                    FixedWeightsJson = table.Column<string>(type: "text", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_overhead_allocation_rules", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "report_schemas",
                schema: "bilans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Jurisdiction = table.Column<int>(type: "integer", nullable: false),
                    StatementType = table.Column<int>(type: "integer", nullable: false),
                    ValidFromYear = table.Column<int>(type: "integer", nullable: false),
                    ValidToYear = table.Column<int>(type: "integer", nullable: true),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_report_schemas", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "saved_analyses",
                schema: "bilans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    NaturalLanguagePrompt = table.Column<string>(type: "text", nullable: false),
                    QueryDslJson = table.Column<string>(type: "text", nullable: false),
                    ChartType = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    IsSharedWithTenant = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_saved_analyses", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "budget_lines",
                schema: "bilans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BudgetVersionId = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    TargetType = table.Column<int>(type: "integer", nullable: false),
                    TargetCode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    TargetLabel = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    DimensionCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    M01 = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    M02 = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    M03 = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    M04 = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    M05 = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    M06 = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    M07 = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    M08 = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    M09 = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    M10 = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    M11 = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    M12 = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_budget_lines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_budget_lines_budget_versions_BudgetVersionId",
                        column: x => x.BudgetVersionId,
                        principalSchema: "bilans",
                        principalTable: "budget_versions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "anomaly_reviews",
                schema: "bilans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    FiscalPeriodId = table.Column<Guid>(type: "uuid", nullable: false),
                    AnomalyKey = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    Comment = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ReviewedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReviewedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_anomaly_reviews", x => x.Id);
                    table.ForeignKey(
                        name: "FK_anomaly_reviews_fiscal_periods_FiscalPeriodId",
                        column: x => x.FiscalPeriodId,
                        principalSchema: "bilans",
                        principalTable: "fiscal_periods",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "financial_notes",
                schema: "bilans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    FiscalPeriodId = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    MarkdownContent = table.Column<string>(type: "text", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ApprovedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_financial_notes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_financial_notes_fiscal_periods_FiscalPeriodId",
                        column: x => x.FiscalPeriodId,
                        principalSchema: "bilans",
                        principalTable: "fiscal_periods",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ledger_entries",
                schema: "bilans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    FiscalPeriodId = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountCode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    PostingDate = table.Column<DateOnly>(type: "date", nullable: false),
                    DocumentDate = table.Column<DateOnly>(type: "date", nullable: true),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: true),
                    DocumentNumber = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    PartnerId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    CorePartnerId = table.Column<Guid>(type: "uuid", nullable: true),
                    PartnerName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Debit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Credit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    RunningBalance = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    CostCenter = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ProfitCenter = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ProjectCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ImportedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ledger_entries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ledger_entries_fiscal_periods_FiscalPeriodId",
                        column: x => x.FiscalPeriodId,
                        principalSchema: "bilans",
                        principalTable: "fiscal_periods",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "report_snapshots",
                schema: "bilans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    FiscalPeriodId = table.Column<Guid>(type: "uuid", nullable: false),
                    CompareFiscalPeriodId = table.Column<Guid>(type: "uuid", nullable: true),
                    SchemaId = table.Column<Guid>(type: "uuid", nullable: false),
                    StatementType = table.Column<int>(type: "integer", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    IsBalanced = table.Column<bool>(type: "boolean", nullable: false),
                    UnmappedAccountsCount = table.Column<int>(type: "integer", nullable: false),
                    DataJson = table.Column<string>(type: "text", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ApprovedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    FinalizedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_report_snapshots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_report_snapshots_fiscal_periods_FiscalPeriodId",
                        column: x => x.FiscalPeriodId,
                        principalSchema: "bilans",
                        principalTable: "fiscal_periods",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "trial_balance_imports",
                schema: "bilans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    FiscalPeriodId = table.Column<Guid>(type: "uuid", nullable: false),
                    TemplateId = table.Column<Guid>(type: "uuid", nullable: true),
                    ImportMode = table.Column<int>(type: "integer", nullable: false),
                    FileName = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                    ImportedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ImportedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    IsBalanced = table.Column<bool>(type: "boolean", nullable: false),
                    TotalOpenDebit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    TotalOpenCredit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    TotalPeriodDebit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    TotalPeriodCredit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    TotalCloseDebit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    TotalCloseCredit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    ValidationStatus = table.Column<int>(type: "integer", nullable: false),
                    ValidationIssuesJson = table.Column<string>(type: "text", nullable: false),
                    IsActiveVersion = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_trial_balance_imports", x => x.Id);
                    table.ForeignKey(
                        name: "FK_trial_balance_imports_fiscal_periods_FiscalPeriodId",
                        column: x => x.FiscalPeriodId,
                        principalSchema: "bilans",
                        principalTable: "fiscal_periods",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "what_if_scenarios",
                schema: "bilans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    FiscalPeriodId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ParametersJson = table.Column<string>(type: "text", nullable: false),
                    ResultSummaryJson = table.Column<string>(type: "text", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_what_if_scenarios", x => x.Id);
                    table.ForeignKey(
                        name: "FK_what_if_scenarios_fiscal_periods_FiscalPeriodId",
                        column: x => x.FiscalPeriodId,
                        principalSchema: "bilans",
                        principalTable: "fiscal_periods",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "report_schema_lines",
                schema: "bilans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SchemaId = table.Column<Guid>(type: "uuid", nullable: false),
                    AopCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Label = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Section = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    IndentLevel = table.Column<int>(type: "integer", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    LineType = table.Column<int>(type: "integer", nullable: false),
                    SignConvention = table.Column<int>(type: "integer", nullable: false),
                    FormulaExpression = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_report_schema_lines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_report_schema_lines_report_schemas_SchemaId",
                        column: x => x.SchemaId,
                        principalSchema: "bilans",
                        principalTable: "report_schemas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "trial_balance_lines",
                schema: "bilans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ImportId = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    FiscalPeriodId = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountCode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    AccountName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    OpenDebit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    OpenCredit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    PeriodDebit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    PeriodCredit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    CloseDebit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    CloseCredit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_trial_balance_lines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_trial_balance_lines_trial_balance_imports_ImportId",
                        column: x => x.ImportId,
                        principalSchema: "bilans",
                        principalTable: "trial_balance_imports",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "account_mappings",
                schema: "bilans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: true),
                    SchemaId = table.Column<Guid>(type: "uuid", nullable: false),
                    SchemaLineId = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountPattern = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    AiConfidence = table.Column<decimal>(type: "numeric(5,4)", precision: 5, scale: 4, nullable: true),
                    AiRationale = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ApprovedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ApprovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_account_mappings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_account_mappings_report_schema_lines_SchemaLineId",
                        column: x => x.SchemaLineId,
                        principalSchema: "bilans",
                        principalTable: "report_schema_lines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_account_mappings_report_schemas_SchemaId",
                        column: x => x.SchemaId,
                        principalSchema: "bilans",
                        principalTable: "report_schemas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_account_mappings_SchemaId",
                schema: "bilans",
                table: "account_mappings",
                column: "SchemaId");

            migrationBuilder.CreateIndex(
                name: "IX_account_mappings_SchemaLineId",
                schema: "bilans",
                table: "account_mappings",
                column: "SchemaLineId");

            migrationBuilder.CreateIndex(
                name: "IX_account_mappings_TenantId_SchemaId_AccountPattern",
                schema: "bilans",
                table: "account_mappings",
                columns: new[] { "TenantId", "SchemaId", "AccountPattern" });

            migrationBuilder.CreateIndex(
                name: "IX_accounting_policies_TenantId_FiscalYear_Version",
                schema: "bilans",
                table: "accounting_policies",
                columns: new[] { "TenantId", "FiscalYear", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_anomaly_reviews_FiscalPeriodId",
                schema: "bilans",
                table: "anomaly_reviews",
                column: "FiscalPeriodId");

            migrationBuilder.CreateIndex(
                name: "IX_anomaly_reviews_TenantId_FiscalPeriodId_AnomalyKey",
                schema: "bilans",
                table: "anomaly_reviews",
                columns: new[] { "TenantId", "FiscalPeriodId", "AnomalyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_budget_lines_BudgetVersionId_TargetType_TargetCode_Dimensio~",
                schema: "bilans",
                table: "budget_lines",
                columns: new[] { "BudgetVersionId", "TargetType", "TargetCode", "DimensionCode" });

            migrationBuilder.CreateIndex(
                name: "IX_budget_lines_TenantId_BudgetVersionId",
                schema: "bilans",
                table: "budget_lines",
                columns: new[] { "TenantId", "BudgetVersionId" });

            migrationBuilder.CreateIndex(
                name: "IX_budget_versions_TenantId_FiscalYear_Name",
                schema: "bilans",
                table: "budget_versions",
                columns: new[] { "TenantId", "FiscalYear", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_controlling_dimensions_TenantId_DimensionType_Code",
                schema: "bilans",
                table: "controlling_dimensions",
                columns: new[] { "TenantId", "DimensionType", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_financial_notes_FiscalPeriodId",
                schema: "bilans",
                table: "financial_notes",
                column: "FiscalPeriodId");

            migrationBuilder.CreateIndex(
                name: "IX_financial_notes_TenantId_FiscalPeriodId_Version",
                schema: "bilans",
                table: "financial_notes",
                columns: new[] { "TenantId", "FiscalPeriodId", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_fiscal_periods_TenantId_Year_Month",
                schema: "bilans",
                table: "fiscal_periods",
                columns: new[] { "TenantId", "Year", "Month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_import_templates_TenantId",
                schema: "bilans",
                table: "import_templates",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_kpi_threshold_configs_TenantId_MetricKey",
                schema: "bilans",
                table: "kpi_threshold_configs",
                columns: new[] { "TenantId", "MetricKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ledger_entries_FiscalPeriodId",
                schema: "bilans",
                table: "ledger_entries",
                column: "FiscalPeriodId");

            migrationBuilder.CreateIndex(
                name: "IX_ledger_entries_TenantId_CorePartnerId",
                schema: "bilans",
                table: "ledger_entries",
                columns: new[] { "TenantId", "CorePartnerId" });

            migrationBuilder.CreateIndex(
                name: "IX_ledger_entries_TenantId_FiscalPeriodId_AccountCode_PostingD~",
                schema: "bilans",
                table: "ledger_entries",
                columns: new[] { "TenantId", "FiscalPeriodId", "AccountCode", "PostingDate" });

            migrationBuilder.CreateIndex(
                name: "IX_ledger_entries_TenantId_FiscalPeriodId_PartnerName_DueDate",
                schema: "bilans",
                table: "ledger_entries",
                columns: new[] { "TenantId", "FiscalPeriodId", "PartnerName", "DueDate" });

            migrationBuilder.CreateIndex(
                name: "IX_ledger_entries_TenantId_FiscalPeriodId_PostingDate_AccountC~",
                schema: "bilans",
                table: "ledger_entries",
                columns: new[] { "TenantId", "FiscalPeriodId", "PostingDate", "AccountCode" });

            migrationBuilder.CreateIndex(
                name: "IX_ledger_entries_TenantId_FiscalPeriodId_ProfitCenter_CostCen~",
                schema: "bilans",
                table: "ledger_entries",
                columns: new[] { "TenantId", "FiscalPeriodId", "ProfitCenter", "CostCenter" });

            migrationBuilder.CreateIndex(
                name: "IX_management_pnl_rules_TenantId_AccountPrefix",
                schema: "bilans",
                table: "management_pnl_rules",
                columns: new[] { "TenantId", "AccountPrefix" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_overhead_allocation_rules_TenantId_IsActive",
                schema: "bilans",
                table: "overhead_allocation_rules",
                columns: new[] { "TenantId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_report_schema_lines_SchemaId_AopCode",
                schema: "bilans",
                table: "report_schema_lines",
                columns: new[] { "SchemaId", "AopCode" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_report_schemas_Code",
                schema: "bilans",
                table: "report_schemas",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_report_snapshots_FiscalPeriodId",
                schema: "bilans",
                table: "report_snapshots",
                column: "FiscalPeriodId");

            migrationBuilder.CreateIndex(
                name: "IX_report_snapshots_TenantId_FiscalPeriodId_StatementType_Vers~",
                schema: "bilans",
                table: "report_snapshots",
                columns: new[] { "TenantId", "FiscalPeriodId", "StatementType", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_saved_analyses_TenantId_CreatedAt",
                schema: "bilans",
                table: "saved_analyses",
                columns: new[] { "TenantId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_trial_balance_imports_FiscalPeriodId",
                schema: "bilans",
                table: "trial_balance_imports",
                column: "FiscalPeriodId");

            migrationBuilder.CreateIndex(
                name: "IX_trial_balance_imports_TenantId_FiscalPeriodId_IsActiveVersi~",
                schema: "bilans",
                table: "trial_balance_imports",
                columns: new[] { "TenantId", "FiscalPeriodId", "IsActiveVersion" });

            migrationBuilder.CreateIndex(
                name: "IX_trial_balance_lines_ImportId_AccountCode",
                schema: "bilans",
                table: "trial_balance_lines",
                columns: new[] { "ImportId", "AccountCode" });

            migrationBuilder.CreateIndex(
                name: "IX_trial_balance_lines_TenantId_FiscalPeriodId_AccountCode",
                schema: "bilans",
                table: "trial_balance_lines",
                columns: new[] { "TenantId", "FiscalPeriodId", "AccountCode" });

            migrationBuilder.CreateIndex(
                name: "IX_what_if_scenarios_FiscalPeriodId",
                schema: "bilans",
                table: "what_if_scenarios",
                column: "FiscalPeriodId");

            migrationBuilder.CreateIndex(
                name: "IX_what_if_scenarios_TenantId_FiscalPeriodId_CreatedAt",
                schema: "bilans",
                table: "what_if_scenarios",
                columns: new[] { "TenantId", "FiscalPeriodId", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "account_mappings",
                schema: "bilans");

            migrationBuilder.DropTable(
                name: "accounting_policies",
                schema: "bilans");

            migrationBuilder.DropTable(
                name: "anomaly_reviews",
                schema: "bilans");

            migrationBuilder.DropTable(
                name: "budget_lines",
                schema: "bilans");

            migrationBuilder.DropTable(
                name: "controlling_dimensions",
                schema: "bilans");

            migrationBuilder.DropTable(
                name: "financial_notes",
                schema: "bilans");

            migrationBuilder.DropTable(
                name: "import_templates",
                schema: "bilans");

            migrationBuilder.DropTable(
                name: "kpi_threshold_configs",
                schema: "bilans");

            migrationBuilder.DropTable(
                name: "ledger_entries",
                schema: "bilans");

            migrationBuilder.DropTable(
                name: "management_pnl_rules",
                schema: "bilans");

            migrationBuilder.DropTable(
                name: "overhead_allocation_rules",
                schema: "bilans");

            migrationBuilder.DropTable(
                name: "report_snapshots",
                schema: "bilans");

            migrationBuilder.DropTable(
                name: "saved_analyses",
                schema: "bilans");

            migrationBuilder.DropTable(
                name: "trial_balance_lines",
                schema: "bilans");

            migrationBuilder.DropTable(
                name: "what_if_scenarios",
                schema: "bilans");

            migrationBuilder.DropTable(
                name: "report_schema_lines",
                schema: "bilans");

            migrationBuilder.DropTable(
                name: "budget_versions",
                schema: "bilans");

            migrationBuilder.DropTable(
                name: "trial_balance_imports",
                schema: "bilans");

            migrationBuilder.DropTable(
                name: "report_schemas",
                schema: "bilans");

            migrationBuilder.DropTable(
                name: "fiscal_periods",
                schema: "bilans");
        }
    }
}
