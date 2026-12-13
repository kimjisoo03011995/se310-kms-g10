using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace Kms.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialKmsSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "age_groups",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    Code = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    Name = table.Column<string>(type: "varchar(80)", maxLength: 80, nullable: false),
                    MinimumCompletedMonths = table.Column<int>(type: "int", nullable: false),
                    MaximumCompletedMonths = table.Column<int>(type: "int", nullable: false),
                    CapacityLimit = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_age_groups", x => x.Id);
                    table.CheckConstraint("ck_age_groups_capacity", "CapacityLimit > 0");
                    table.CheckConstraint("ck_age_groups_months", "MinimumCompletedMonths >= 0 AND MaximumCompletedMonths >= MinimumCompletedMonths");
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "growth_references",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    Version = table.Column<string>(type: "varchar(48)", maxLength: 48, nullable: false),
                    Sex = table.Column<int>(type: "int", nullable: false),
                    Indicator = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false),
                    Axis = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false),
                    AxisValue = table.Column<int>(type: "int", nullable: false),
                    L = table.Column<decimal>(type: "decimal(16,9)", precision: 16, scale: 9, nullable: false),
                    M = table.Column<decimal>(type: "decimal(16,9)", precision: 16, scale: 9, nullable: false),
                    S = table.Column<decimal>(type: "decimal(16,9)", precision: 16, scale: 9, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_growth_references", x => x.Id);
                    table.UniqueConstraint("ak_growth_reference_indicator", x => new { x.Id, x.Indicator });
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "ingredients",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    Name = table.Column<string>(type: "varchar(120)", maxLength: 120, nullable: false),
                    EnergyKcalPer100G = table.Column<decimal>(type: "decimal(9,3)", precision: 9, scale: 3, nullable: false),
                    ProteinGramsPer100G = table.Column<decimal>(type: "decimal(8,3)", precision: 8, scale: 3, nullable: false),
                    FatGramsPer100G = table.Column<decimal>(type: "decimal(8,3)", precision: 8, scale: 3, nullable: false),
                    CarbohydrateGramsPer100G = table.Column<decimal>(type: "decimal(8,3)", precision: 8, scale: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ingredients", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "roles",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    Name = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true),
                    NormalizedName = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true),
                    ConcurrencyStamp = table.Column<string>(type: "longtext", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_roles", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "school_years",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    Code = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    StartsOn = table.Column<DateOnly>(type: "date", nullable: false),
                    EndsOn = table.Column<DateOnly>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_school_years", x => x.Id);
                    table.CheckConstraint("ck_school_year_dates", "EndsOn >= StartsOn");
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "users",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    DisplayName = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: false),
                    UserName = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true),
                    NormalizedUserName = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true),
                    Email = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true),
                    NormalizedEmail = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true),
                    EmailConfirmed = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    PasswordHash = table.Column<string>(type: "longtext", nullable: true),
                    SecurityStamp = table.Column<string>(type: "longtext", nullable: true),
                    ConcurrencyStamp = table.Column<string>(type: "longtext", nullable: true),
                    PhoneNumber = table.Column<string>(type: "longtext", nullable: true),
                    PhoneNumberConfirmed = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    TwoFactorEnabled = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    LockoutEnd = table.Column<DateTimeOffset>(type: "datetime", nullable: true),
                    LockoutEnabled = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    AccessFailedCount = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_users", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "fee_schedules",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    AgeGroupId = table.Column<long>(type: "bigint", nullable: false),
                    EffectiveFromMonth = table.Column<DateOnly>(type: "date", nullable: false),
                    TuitionAmount = table.Column<decimal>(type: "decimal(15,0)", precision: 15, scale: 0, nullable: false),
                    DailyMealAmount = table.Column<decimal>(type: "decimal(15,0)", precision: 15, scale: 0, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_fee_schedules", x => x.Id);
                    table.CheckConstraint("ck_fee_schedule_amounts", "TuitionAmount >= 0 AND DailyMealAmount >= 0");
                    table.ForeignKey(
                        name: "FK_fee_schedules_age_groups_AgeGroupId",
                        column: x => x.AgeGroupId,
                        principalTable: "age_groups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "nutrition_targets",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    AgeGroupId = table.Column<long>(type: "bigint", nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    MinEnergyKcal = table.Column<int>(type: "int", nullable: false),
                    MaxEnergyKcal = table.Column<int>(type: "int", nullable: false),
                    MinProteinPercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    MaxProteinPercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    MinFatPercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    MaxFatPercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    MinCarbohydratePercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    MaxCarbohydratePercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_nutrition_targets", x => x.Id);
                    table.CheckConstraint("ck_nutrition_target_energy", "MinEnergyKcal > 0 AND MaxEnergyKcal >= MinEnergyKcal");
                    table.ForeignKey(
                        name: "FK_nutrition_targets_age_groups_AgeGroupId",
                        column: x => x.AgeGroupId,
                        principalTable: "age_groups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "role_claims",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    RoleId = table.Column<long>(type: "bigint", nullable: false),
                    ClaimType = table.Column<string>(type: "longtext", nullable: true),
                    ClaimValue = table.Column<string>(type: "longtext", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_role_claims", x => x.Id);
                    table.ForeignKey(
                        name: "FK_role_claims_roles_RoleId",
                        column: x => x.RoleId,
                        principalTable: "roles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "classrooms",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    SchoolYearId = table.Column<long>(type: "bigint", nullable: false),
                    AgeGroupId = table.Column<long>(type: "bigint", nullable: false),
                    Code = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false),
                    Name = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    Capacity = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_classrooms", x => x.Id);
                    table.CheckConstraint("ck_classrooms_capacity", "Capacity > 0");
                    table.ForeignKey(
                        name: "FK_classrooms_age_groups_AgeGroupId",
                        column: x => x.AgeGroupId,
                        principalTable: "age_groups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_classrooms_school_years_SchoolYearId",
                        column: x => x.SchoolYearId,
                        principalTable: "school_years",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "audit_events",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    ActorUserId = table.Column<long>(type: "bigint", nullable: true),
                    Action = table.Column<string>(type: "varchar(80)", maxLength: 80, nullable: false),
                    ResourceType = table.Column<string>(type: "varchar(80)", maxLength: 80, nullable: false),
                    ResourceKey = table.Column<string>(type: "varchar(80)", maxLength: 80, nullable: false),
                    Outcome = table.Column<string>(type: "varchar(48)", maxLength: 48, nullable: false),
                    OccurredAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_audit_events", x => x.Id);
                    table.ForeignKey(
                        name: "FK_audit_events_users_ActorUserId",
                        column: x => x.ActorUserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "ingredient_movements",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    IngredientId = table.Column<long>(type: "bigint", nullable: false),
                    RecordedById = table.Column<long>(type: "bigint", nullable: false),
                    QuantityChangeGrams = table.Column<decimal>(type: "decimal(14,3)", precision: 14, scale: 3, nullable: false),
                    Reason = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ingredient_movements", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ingredient_movements_ingredients_IngredientId",
                        column: x => x.IngredientId,
                        principalTable: "ingredients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ingredient_movements_users_RecordedById",
                        column: x => x.RecordedById,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "notifications",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    RecipientId = table.Column<long>(type: "bigint", nullable: false),
                    EventKey = table.Column<string>(type: "varchar(120)", maxLength: 120, nullable: false),
                    Title = table.Column<string>(type: "varchar(160)", maxLength: 160, nullable: false),
                    Body = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: false),
                    RelativeUrl = table.Column<string>(type: "varchar(255)", maxLength: 255, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ReadAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notifications", x => x.Id);
                    table.ForeignKey(
                        name: "FK_notifications_users_RecipientId",
                        column: x => x.RecipientId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "stored_files",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    StorageKey = table.Column<string>(type: "varchar(255)", maxLength: 255, nullable: false),
                    ContentType = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    OriginalName = table.Column<string>(type: "varchar(255)", maxLength: 255, nullable: false),
                    Sha256 = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    UploadedById = table.Column<long>(type: "bigint", nullable: false),
                    UploadedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_stored_files", x => x.Id);
                    table.ForeignKey(
                        name: "FK_stored_files_users_UploadedById",
                        column: x => x.UploadedById,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "user_claims",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    ClaimType = table.Column<string>(type: "longtext", nullable: true),
                    ClaimValue = table.Column<string>(type: "longtext", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_claims", x => x.Id);
                    table.ForeignKey(
                        name: "FK_user_claims_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "user_logins",
                columns: table => new
                {
                    LoginProvider = table.Column<string>(type: "varchar(255)", nullable: false),
                    ProviderKey = table.Column<string>(type: "varchar(255)", nullable: false),
                    ProviderDisplayName = table.Column<string>(type: "longtext", nullable: true),
                    UserId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_logins", x => new { x.LoginProvider, x.ProviderKey });
                    table.ForeignKey(
                        name: "FK_user_logins_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "user_roles",
                columns: table => new
                {
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    RoleId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_roles", x => new { x.UserId, x.RoleId });
                    table.ForeignKey(
                        name: "FK_user_roles_roles_RoleId",
                        column: x => x.RoleId,
                        principalTable: "roles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_user_roles_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "user_tokens",
                columns: table => new
                {
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    LoginProvider = table.Column<string>(type: "varchar(255)", nullable: false),
                    Name = table.Column<string>(type: "varchar(255)", nullable: false),
                    Value = table.Column<string>(type: "longtext", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_tokens", x => new { x.UserId, x.LoginProvider, x.Name });
                    table.ForeignKey(
                        name: "FK_user_tokens_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "weekly_menus",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    AgeGroupId = table.Column<long>(type: "bigint", nullable: false),
                    WeekStartsOn = table.Column<DateOnly>(type: "date", nullable: false),
                    CreatedById = table.Column<long>(type: "bigint", nullable: false),
                    PublishedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_weekly_menus", x => x.Id);
                    table.ForeignKey(
                        name: "FK_weekly_menus_age_groups_AgeGroupId",
                        column: x => x.AgeGroupId,
                        principalTable: "age_groups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_weekly_menus_users_CreatedById",
                        column: x => x.CreatedById,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "camera_devices",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    ClassroomId = table.Column<long>(type: "bigint", nullable: false),
                    Name = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    RecorderKey = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    ChannelKey = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    RetentionDays = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "tinyint(1)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_camera_devices", x => x.Id);
                    table.ForeignKey(
                        name: "FK_camera_devices_classrooms_ClassroomId",
                        column: x => x.ClassroomId,
                        principalTable: "classrooms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "class_assignments",
                columns: table => new
                {
                    ClassroomId = table.Column<long>(type: "bigint", nullable: false),
                    StaffUserId = table.Column<long>(type: "bigint", nullable: false),
                    StartsOn = table.Column<DateOnly>(type: "date", nullable: false),
                    EndsOn = table.Column<DateOnly>(type: "date", nullable: true),
                    Role = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_class_assignments", x => new { x.ClassroomId, x.StaffUserId, x.StartsOn });
                    table.CheckConstraint("ck_class_assignment_dates", "EndsOn IS NULL OR EndsOn >= StartsOn");
                    table.ForeignKey(
                        name: "FK_class_assignments_classrooms_ClassroomId",
                        column: x => x.ClassroomId,
                        principalTable: "classrooms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_class_assignments_users_StaffUserId",
                        column: x => x.StaffUserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "meal_rosters",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    ClassroomId = table.Column<long>(type: "bigint", nullable: false),
                    SchoolDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ClosedById = table.Column<long>(type: "bigint", nullable: true),
                    ClosedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_meal_rosters", x => x.Id);
                    table.ForeignKey(
                        name: "FK_meal_rosters_classrooms_ClassroomId",
                        column: x => x.ClassroomId,
                        principalTable: "classrooms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_meal_rosters_users_ClosedById",
                        column: x => x.ClosedById,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "pickup_sessions",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    ClassroomId = table.Column<long>(type: "bigint", nullable: false),
                    SchoolDate = table.Column<DateOnly>(type: "date", nullable: false),
                    OpenedById = table.Column<long>(type: "bigint", nullable: false),
                    TokenHash = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    OpenedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ClosedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pickup_sessions", x => x.Id);
                    table.CheckConstraint("ck_pickup_session_window", "ExpiresAtUtc > OpenedAtUtc");
                    table.ForeignKey(
                        name: "FK_pickup_sessions_classrooms_ClassroomId",
                        column: x => x.ClassroomId,
                        principalTable: "classrooms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_pickup_sessions_users_OpenedById",
                        column: x => x.OpenedById,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "enrollment_applications",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    SchoolYearId = table.Column<long>(type: "bigint", nullable: false),
                    SubmittedById = table.Column<long>(type: "bigint", nullable: false),
                    GuardianUserId = table.Column<long>(type: "bigint", nullable: false),
                    BirthCertificateFileId = table.Column<long>(type: "bigint", nullable: true),
                    ChildName = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: false),
                    DateOfBirth = table.Column<DateOnly>(type: "date", nullable: false),
                    Sex = table.Column<int>(type: "int", nullable: false),
                    Channel = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false),
                    Status = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false),
                    WaitlistPosition = table.Column<int>(type: "int", nullable: true),
                    ReviewedById = table.Column<long>(type: "bigint", nullable: true),
                    ReviewNotes = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true),
                    SubmittedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ReviewedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_enrollment_applications", x => x.Id);
                    table.ForeignKey(
                        name: "FK_enrollment_applications_school_years_SchoolYearId",
                        column: x => x.SchoolYearId,
                        principalTable: "school_years",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_enrollment_applications_stored_files_BirthCertificateFileId",
                        column: x => x.BirthCertificateFileId,
                        principalTable: "stored_files",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_enrollment_applications_users_GuardianUserId",
                        column: x => x.GuardianUserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_enrollment_applications_users_ReviewedById",
                        column: x => x.ReviewedById,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_enrollment_applications_users_SubmittedById",
                        column: x => x.SubmittedById,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "menu_portions",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    WeeklyMenuId = table.Column<long>(type: "bigint", nullable: false),
                    ServesOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Slot = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false),
                    DishName = table.Column<string>(type: "varchar(120)", maxLength: 120, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_menu_portions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_menu_portions_weekly_menus_WeeklyMenuId",
                        column: x => x.WeeklyMenuId,
                        principalTable: "weekly_menus",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "students",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    Code = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false),
                    FullName = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: false),
                    DateOfBirth = table.Column<DateOnly>(type: "date", nullable: false),
                    Sex = table.Column<int>(type: "int", nullable: false),
                    EnrollmentApplicationId = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_students", x => x.Id);
                    table.ForeignKey(
                        name: "FK_students_enrollment_applications_EnrollmentApplicationId",
                        column: x => x.EnrollmentApplicationId,
                        principalTable: "enrollment_applications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "menu_portion_ingredients",
                columns: table => new
                {
                    MenuPortionId = table.Column<long>(type: "bigint", nullable: false),
                    IngredientId = table.Column<long>(type: "bigint", nullable: false),
                    GramsPerChild = table.Column<decimal>(type: "decimal(9,3)", precision: 9, scale: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_menu_portion_ingredients", x => new { x.MenuPortionId, x.IngredientId });
                    table.CheckConstraint("ck_menu_ingredient_grams", "GramsPerChild > 0");
                    table.ForeignKey(
                        name: "FK_menu_portion_ingredients_ingredients_IngredientId",
                        column: x => x.IngredientId,
                        principalTable: "ingredients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_menu_portion_ingredients_menu_portions_MenuPortionId",
                        column: x => x.MenuPortionId,
                        principalTable: "menu_portions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "attendance_records",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    StudentId = table.Column<long>(type: "bigint", nullable: false),
                    ClassroomId = table.Column<long>(type: "bigint", nullable: false),
                    SchoolDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false),
                    CheckedInAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    CheckedInById = table.Column<long>(type: "bigint", nullable: true),
                    TemperatureCelsius = table.Column<decimal>(type: "decimal(4,1)", precision: 4, scale: 1, nullable: true),
                    CheckedOutAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_attendance_records", x => x.Id);
                    table.ForeignKey(
                        name: "FK_attendance_records_classrooms_ClassroomId",
                        column: x => x.ClassroomId,
                        principalTable: "classrooms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_attendance_records_students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_attendance_records_users_CheckedInById",
                        column: x => x.CheckedInById,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "camera_requests",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    Code = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    StudentId = table.Column<long>(type: "bigint", nullable: false),
                    CameraDeviceId = table.Column<long>(type: "bigint", nullable: false),
                    RequestedById = table.Column<long>(type: "bigint", nullable: false),
                    IncidentStartsAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    IncidentEndsAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Reason = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: false),
                    Status = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false),
                    RequestedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ReviewedById = table.Column<long>(type: "bigint", nullable: true),
                    ReviewedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    ReviewNotes = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_camera_requests", x => x.Id);
                    table.CheckConstraint("ck_camera_request_interval", "IncidentEndsAtUtc > IncidentStartsAtUtc AND IncidentEndsAtUtc <= DATE_ADD(IncidentStartsAtUtc, INTERVAL 60 MINUTE)");
                    table.ForeignKey(
                        name: "FK_camera_requests_camera_devices_CameraDeviceId",
                        column: x => x.CameraDeviceId,
                        principalTable: "camera_devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_camera_requests_students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_camera_requests_users_RequestedById",
                        column: x => x.RequestedById,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_camera_requests_users_ReviewedById",
                        column: x => x.ReviewedById,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "daily_journals",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    StudentId = table.Column<long>(type: "bigint", nullable: false),
                    ClassroomId = table.Column<long>(type: "bigint", nullable: false),
                    SchoolDate = table.Column<DateOnly>(type: "date", nullable: false),
                    AuthorUserId = table.Column<long>(type: "bigint", nullable: false),
                    Meals = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true),
                    Sleep = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true),
                    Hygiene = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true),
                    Activities = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true),
                    HealthNotes = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true),
                    IsUrgent = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    PublishedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_daily_journals", x => x.Id);
                    table.ForeignKey(
                        name: "FK_daily_journals_classrooms_ClassroomId",
                        column: x => x.ClassroomId,
                        principalTable: "classrooms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_daily_journals_students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_daily_journals_users_AuthorUserId",
                        column: x => x.AuthorUserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "fee_invoices",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    Code = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    StudentId = table.Column<long>(type: "bigint", nullable: false),
                    ClassroomId = table.Column<long>(type: "bigint", nullable: false),
                    FeeScheduleId = table.Column<long>(type: "bigint", nullable: false),
                    BillingMonth = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false),
                    TotalAmount = table.Column<decimal>(type: "decimal(15,0)", precision: 15, scale: 0, nullable: false),
                    IssuedById = table.Column<long>(type: "bigint", nullable: false),
                    IssuedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_fee_invoices", x => x.Id);
                    table.CheckConstraint("ck_fee_invoice_month", "DAYOFMONTH(BillingMonth) = 1");
                    table.ForeignKey(
                        name: "FK_fee_invoices_classrooms_ClassroomId",
                        column: x => x.ClassroomId,
                        principalTable: "classrooms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_fee_invoices_fee_schedules_FeeScheduleId",
                        column: x => x.FeeScheduleId,
                        principalTable: "fee_schedules",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_fee_invoices_students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_fee_invoices_users_IssuedById",
                        column: x => x.IssuedById,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "growth_records",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    StudentId = table.Column<long>(type: "bigint", nullable: false),
                    RecordedById = table.Column<long>(type: "bigint", nullable: false),
                    MeasuredOn = table.Column<DateOnly>(type: "date", nullable: false),
                    WeightKg = table.Column<decimal>(type: "decimal(7,3)", precision: 7, scale: 3, nullable: false),
                    StatureCm = table.Column<decimal>(type: "decimal(6,2)", precision: 6, scale: 2, nullable: false),
                    StatureMethod = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_growth_records", x => x.Id);
                    table.CheckConstraint("ck_growth_measurements", "WeightKg > 0 AND StatureCm > 0");
                    table.ForeignKey(
                        name: "FK_growth_records_students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_growth_records_users_RecordedById",
                        column: x => x.RecordedById,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "guardian_students",
                columns: table => new
                {
                    StudentId = table.Column<long>(type: "bigint", nullable: false),
                    GuardianUserId = table.Column<long>(type: "bigint", nullable: false),
                    Relationship = table.Column<string>(type: "varchar(48)", maxLength: 48, nullable: false),
                    CanPickUp = table.Column<bool>(type: "tinyint(1)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_guardian_students", x => new { x.StudentId, x.GuardianUserId });
                    table.ForeignKey(
                        name: "FK_guardian_students_students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_guardian_students_users_GuardianUserId",
                        column: x => x.GuardianUserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "health_records",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    StudentId = table.Column<long>(type: "bigint", nullable: false),
                    RecordedById = table.Column<long>(type: "bigint", nullable: false),
                    ExaminedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Notes = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_health_records", x => x.Id);
                    table.ForeignKey(
                        name: "FK_health_records_students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_health_records_users_RecordedById",
                        column: x => x.RecordedById,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "messages",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    StudentId = table.Column<long>(type: "bigint", nullable: false),
                    SenderId = table.Column<long>(type: "bigint", nullable: false),
                    RecipientId = table.Column<long>(type: "bigint", nullable: false),
                    Body = table.Column<string>(type: "varchar(4000)", maxLength: 4000, nullable: false),
                    SentAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ReadAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_messages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_messages_students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_messages_users_RecipientId",
                        column: x => x.RecipientId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_messages_users_SenderId",
                        column: x => x.SenderId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "student_allergies",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    StudentId = table.Column<long>(type: "bigint", nullable: false),
                    RecordedById = table.Column<long>(type: "bigint", nullable: false),
                    Allergen = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: false),
                    Instructions = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_student_allergies", x => x.Id);
                    table.ForeignKey(
                        name: "FK_student_allergies_students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_student_allergies_users_RecordedById",
                        column: x => x.RecordedById,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "student_placements",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    StudentId = table.Column<long>(type: "bigint", nullable: false),
                    ClassroomId = table.Column<long>(type: "bigint", nullable: false),
                    StartsOn = table.Column<DateOnly>(type: "date", nullable: false),
                    EndsOn = table.Column<DateOnly>(type: "date", nullable: true),
                    ApprovedById = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_student_placements", x => x.Id);
                    table.CheckConstraint("ck_student_placement_dates", "EndsOn IS NULL OR EndsOn >= StartsOn");
                    table.ForeignKey(
                        name: "FK_student_placements_classrooms_ClassroomId",
                        column: x => x.ClassroomId,
                        principalTable: "classrooms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_student_placements_students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_student_placements_users_ApprovedById",
                        column: x => x.ApprovedById,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "vaccination_records",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    StudentId = table.Column<long>(type: "bigint", nullable: false),
                    RecordedById = table.Column<long>(type: "bigint", nullable: false),
                    Vaccine = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: false),
                    DoseNumber = table.Column<int>(type: "int", nullable: false),
                    GivenOn = table.Column<DateOnly>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_vaccination_records", x => x.Id);
                    table.ForeignKey(
                        name: "FK_vaccination_records_students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_vaccination_records_users_RecordedById",
                        column: x => x.RecordedById,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "camera_evidence",
                columns: table => new
                {
                    CameraRequestId = table.Column<long>(type: "bigint", nullable: false),
                    StoredFileId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_camera_evidence", x => new { x.CameraRequestId, x.StoredFileId });
                    table.ForeignKey(
                        name: "FK_camera_evidence_camera_requests_CameraRequestId",
                        column: x => x.CameraRequestId,
                        principalTable: "camera_requests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_camera_evidence_stored_files_StoredFileId",
                        column: x => x.StoredFileId,
                        principalTable: "stored_files",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "camera_export_jobs",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    CameraRequestId = table.Column<long>(type: "bigint", nullable: false),
                    Status = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false),
                    AttemptCount = table.Column<int>(type: "int", nullable: false),
                    EnqueuedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    LastAttemptAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    CompletedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    OutputFileId = table.Column<long>(type: "bigint", nullable: true),
                    FailureMessage = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_camera_export_jobs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_camera_export_jobs_camera_requests_CameraRequestId",
                        column: x => x.CameraRequestId,
                        principalTable: "camera_requests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_camera_export_jobs_stored_files_OutputFileId",
                        column: x => x.OutputFileId,
                        principalTable: "stored_files",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "incident_minutes",
                columns: table => new
                {
                    CameraRequestId = table.Column<long>(type: "bigint", nullable: false),
                    RecordedById = table.Column<long>(type: "bigint", nullable: false),
                    SignedDocumentFileId = table.Column<long>(type: "bigint", nullable: true),
                    Conclusion = table.Column<string>(type: "varchar(4000)", maxLength: 4000, nullable: false),
                    ClosedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_incident_minutes", x => x.CameraRequestId);
                    table.ForeignKey(
                        name: "FK_incident_minutes_camera_requests_CameraRequestId",
                        column: x => x.CameraRequestId,
                        principalTable: "camera_requests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_incident_minutes_stored_files_SignedDocumentFileId",
                        column: x => x.SignedDocumentFileId,
                        principalTable: "stored_files",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_incident_minutes_users_RecordedById",
                        column: x => x.RecordedById,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "viewing_appointments",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    CameraRequestId = table.Column<long>(type: "bigint", nullable: false),
                    ScheduledById = table.Column<long>(type: "bigint", nullable: false),
                    StartsAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Location = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: false),
                    CancelledAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_viewing_appointments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_viewing_appointments_camera_requests_CameraRequestId",
                        column: x => x.CameraRequestId,
                        principalTable: "camera_requests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_viewing_appointments_users_ScheduledById",
                        column: x => x.ScheduledById,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "journal_attachments",
                columns: table => new
                {
                    DailyJournalId = table.Column<long>(type: "bigint", nullable: false),
                    StoredFileId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_journal_attachments", x => new { x.DailyJournalId, x.StoredFileId });
                    table.ForeignKey(
                        name: "FK_journal_attachments_daily_journals_DailyJournalId",
                        column: x => x.DailyJournalId,
                        principalTable: "daily_journals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_journal_attachments_stored_files_StoredFileId",
                        column: x => x.StoredFileId,
                        principalTable: "stored_files",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "payments",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    FeeInvoiceId = table.Column<long>(type: "bigint", nullable: false),
                    Method = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(15,0)", precision: 15, scale: 0, nullable: false),
                    BankReference = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true),
                    ConfirmedById = table.Column<long>(type: "bigint", nullable: false),
                    ReceivedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ConfirmedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payments", x => x.Id);
                    table.CheckConstraint("ck_payment_amount", "Amount > 0");
                    table.ForeignKey(
                        name: "FK_payments_fee_invoices_FeeInvoiceId",
                        column: x => x.FeeInvoiceId,
                        principalTable: "fee_invoices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_payments_users_ConfirmedById",
                        column: x => x.ConfirmedById,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "growth_assessments",
                columns: table => new
                {
                    GrowthRecordId = table.Column<long>(type: "bigint", nullable: false),
                    Indicator = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false),
                    GrowthReferenceId = table.Column<long>(type: "bigint", nullable: false),
                    ZScore = table.Column<decimal>(type: "decimal(8,4)", precision: 8, scale: 4, nullable: false),
                    AlertCategory = table.Column<string>(type: "varchar(80)", maxLength: 80, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_growth_assessments", x => new { x.GrowthRecordId, x.Indicator });
                    table.ForeignKey(
                        name: "FK_growth_assessments_growth_records_GrowthRecordId",
                        column: x => x.GrowthRecordId,
                        principalTable: "growth_records",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_growth_assessments_growth_references_GrowthReferenceId_Indic~",
                        columns: x => new { x.GrowthReferenceId, x.Indicator },
                        principalTable: "growth_references",
                        principalColumns: new[] { "Id", "Indicator" },
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "leave_requests",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    StudentId = table.Column<long>(type: "bigint", nullable: false),
                    GuardianUserId = table.Column<long>(type: "bigint", nullable: false),
                    StartsOn = table.Column<DateOnly>(type: "date", nullable: false),
                    EndsOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Reason = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: false),
                    Status = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false),
                    SubmittedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ReviewedById = table.Column<long>(type: "bigint", nullable: true),
                    ReviewedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    ReviewNotes = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_leave_requests", x => x.Id);
                    table.CheckConstraint("ck_leave_dates", "EndsOn >= StartsOn");
                    table.ForeignKey(
                        name: "FK_leave_requests_guardian_students_StudentId_GuardianUserId",
                        columns: x => new { x.StudentId, x.GuardianUserId },
                        principalTable: "guardian_students",
                        principalColumns: new[] { "StudentId", "GuardianUserId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_leave_requests_users_ReviewedById",
                        column: x => x.ReviewedById,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "pickup_delegations",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    StudentId = table.Column<long>(type: "bigint", nullable: false),
                    GuardianUserId = table.Column<long>(type: "bigint", nullable: false),
                    DelegateUserId = table.Column<long>(type: "bigint", nullable: true),
                    DelegateName = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: false),
                    DelegatePhone = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    IdentityNumberCiphertext = table.Column<string>(type: "varchar(512)", maxLength: 512, nullable: false),
                    PhotoFileId = table.Column<long>(type: "bigint", nullable: false),
                    AuthorizedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ValidFromUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ValidUntilUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    RevokedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pickup_delegations", x => x.Id);
                    table.CheckConstraint("ck_pickup_delegation_window", "ValidUntilUtc > ValidFromUtc");
                    table.ForeignKey(
                        name: "FK_pickup_delegations_guardian_students_StudentId_GuardianUserId",
                        columns: x => new { x.StudentId, x.GuardianUserId },
                        principalTable: "guardian_students",
                        principalColumns: new[] { "StudentId", "GuardianUserId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_pickup_delegations_stored_files_PhotoFileId",
                        column: x => x.PhotoFileId,
                        principalTable: "stored_files",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_pickup_delegations_users_DelegateUserId",
                        column: x => x.DelegateUserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "receipts",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    PaymentId = table.Column<long>(type: "bigint", nullable: false),
                    Code = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    IssuedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_receipts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_receipts_payments_PaymentId",
                        column: x => x.PaymentId,
                        principalTable: "payments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "meal_roster_entries",
                columns: table => new
                {
                    MealRosterId = table.Column<long>(type: "bigint", nullable: false),
                    StudentId = table.Column<long>(type: "bigint", nullable: false),
                    AttendanceRecordId = table.Column<long>(type: "bigint", nullable: true),
                    LeaveRequestId = table.Column<long>(type: "bigint", nullable: true),
                    MealsServed = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    IsRefundable = table.Column<bool>(type: "tinyint(1)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_meal_roster_entries", x => new { x.MealRosterId, x.StudentId });
                    table.ForeignKey(
                        name: "FK_meal_roster_entries_attendance_records_AttendanceRecordId",
                        column: x => x.AttendanceRecordId,
                        principalTable: "attendance_records",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_meal_roster_entries_leave_requests_LeaveRequestId",
                        column: x => x.LeaveRequestId,
                        principalTable: "leave_requests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_meal_roster_entries_meal_rosters_MealRosterId",
                        column: x => x.MealRosterId,
                        principalTable: "meal_rosters",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_meal_roster_entries_students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "pickup_requests",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    AttendanceRecordId = table.Column<long>(type: "bigint", nullable: false),
                    PickupSessionId = table.Column<long>(type: "bigint", nullable: false),
                    RequestedById = table.Column<long>(type: "bigint", nullable: false),
                    PickupDelegationId = table.Column<long>(type: "bigint", nullable: true),
                    Status = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false),
                    RequestedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ReviewedById = table.Column<long>(type: "bigint", nullable: true),
                    ReviewedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    RejectionReason = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pickup_requests", x => x.Id);
                    table.UniqueConstraint("ak_pickup_request_attendance", x => new { x.Id, x.AttendanceRecordId });
                    table.ForeignKey(
                        name: "FK_pickup_requests_attendance_records_AttendanceRecordId",
                        column: x => x.AttendanceRecordId,
                        principalTable: "attendance_records",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_pickup_requests_pickup_delegations_PickupDelegationId",
                        column: x => x.PickupDelegationId,
                        principalTable: "pickup_delegations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_pickup_requests_pickup_sessions_PickupSessionId",
                        column: x => x.PickupSessionId,
                        principalTable: "pickup_sessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_pickup_requests_users_RequestedById",
                        column: x => x.RequestedById,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_pickup_requests_users_ReviewedById",
                        column: x => x.ReviewedById,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "invoice_lines",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    FeeInvoiceId = table.Column<long>(type: "bigint", nullable: false),
                    Kind = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false),
                    Description = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false),
                    UnitAmount = table.Column<decimal>(type: "decimal(15,0)", precision: 15, scale: 0, nullable: false),
                    RefundMealRosterId = table.Column<long>(type: "bigint", nullable: true),
                    RefundStudentId = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_invoice_lines", x => x.Id);
                    table.CheckConstraint("ck_invoice_line_source", "Quantity > 0 AND ((Kind = 'MealRefund' AND RefundMealRosterId IS NOT NULL AND RefundStudentId IS NOT NULL AND UnitAmount <= 0) OR (Kind <> 'MealRefund' AND RefundMealRosterId IS NULL AND RefundStudentId IS NULL AND UnitAmount >= 0))");
                    table.ForeignKey(
                        name: "FK_invoice_lines_fee_invoices_FeeInvoiceId",
                        column: x => x.FeeInvoiceId,
                        principalTable: "fee_invoices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_invoice_lines_meal_roster_entries_RefundMealRosterId_RefundS~",
                        columns: x => new { x.RefundMealRosterId, x.RefundStudentId },
                        principalTable: "meal_roster_entries",
                        principalColumns: new[] { "MealRosterId", "StudentId" },
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "pickup_handovers",
                columns: table => new
                {
                    AttendanceRecordId = table.Column<long>(type: "bigint", nullable: false),
                    PickupRequestId = table.Column<long>(type: "bigint", nullable: false),
                    ConfirmedById = table.Column<long>(type: "bigint", nullable: false),
                    RecipientName = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: false),
                    ReleasedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pickup_handovers", x => x.AttendanceRecordId);
                    table.ForeignKey(
                        name: "FK_pickup_handovers_attendance_records_AttendanceRecordId",
                        column: x => x.AttendanceRecordId,
                        principalTable: "attendance_records",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_pickup_handovers_pickup_requests_PickupRequestId_AttendanceR~",
                        columns: x => new { x.PickupRequestId, x.AttendanceRecordId },
                        principalTable: "pickup_requests",
                        principalColumns: new[] { "Id", "AttendanceRecordId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_pickup_handovers_users_ConfirmedById",
                        column: x => x.ConfirmedById,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "security_alerts",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    ClassroomId = table.Column<long>(type: "bigint", nullable: false),
                    PickupRequestId = table.Column<long>(type: "bigint", nullable: true),
                    RaisedById = table.Column<long>(type: "bigint", nullable: false),
                    Reason = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: false),
                    RaisedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ResolvedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_security_alerts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_security_alerts_classrooms_ClassroomId",
                        column: x => x.ClassroomId,
                        principalTable: "classrooms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_security_alerts_pickup_requests_PickupRequestId",
                        column: x => x.PickupRequestId,
                        principalTable: "pickup_requests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_security_alerts_users_RaisedById",
                        column: x => x.RaisedById,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_age_groups_Code",
                table: "age_groups",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_attendance_records_CheckedInById",
                table: "attendance_records",
                column: "CheckedInById");

            migrationBuilder.CreateIndex(
                name: "IX_attendance_records_ClassroomId_SchoolDate_Status",
                table: "attendance_records",
                columns: new[] { "ClassroomId", "SchoolDate", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_attendance_records_StudentId_SchoolDate",
                table: "attendance_records",
                columns: new[] { "StudentId", "SchoolDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_audit_events_ActorUserId",
                table: "audit_events",
                column: "ActorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_audit_events_ResourceType_ResourceKey_OccurredAtUtc",
                table: "audit_events",
                columns: new[] { "ResourceType", "ResourceKey", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_camera_devices_ClassroomId",
                table: "camera_devices",
                column: "ClassroomId");

            migrationBuilder.CreateIndex(
                name: "IX_camera_devices_RecorderKey_ChannelKey",
                table: "camera_devices",
                columns: new[] { "RecorderKey", "ChannelKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_camera_evidence_StoredFileId",
                table: "camera_evidence",
                column: "StoredFileId");

            migrationBuilder.CreateIndex(
                name: "IX_camera_export_jobs_CameraRequestId",
                table: "camera_export_jobs",
                column: "CameraRequestId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_camera_export_jobs_OutputFileId",
                table: "camera_export_jobs",
                column: "OutputFileId");

            migrationBuilder.CreateIndex(
                name: "IX_camera_export_jobs_Status_EnqueuedAtUtc",
                table: "camera_export_jobs",
                columns: new[] { "Status", "EnqueuedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_camera_requests_CameraDeviceId",
                table: "camera_requests",
                column: "CameraDeviceId");

            migrationBuilder.CreateIndex(
                name: "IX_camera_requests_Code",
                table: "camera_requests",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_camera_requests_RequestedById",
                table: "camera_requests",
                column: "RequestedById");

            migrationBuilder.CreateIndex(
                name: "IX_camera_requests_ReviewedById",
                table: "camera_requests",
                column: "ReviewedById");

            migrationBuilder.CreateIndex(
                name: "IX_camera_requests_Status_RequestedAtUtc",
                table: "camera_requests",
                columns: new[] { "Status", "RequestedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_camera_requests_StudentId",
                table: "camera_requests",
                column: "StudentId");

            migrationBuilder.CreateIndex(
                name: "IX_class_assignments_StaffUserId",
                table: "class_assignments",
                column: "StaffUserId");

            migrationBuilder.CreateIndex(
                name: "IX_classrooms_AgeGroupId",
                table: "classrooms",
                column: "AgeGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_classrooms_SchoolYearId_Code",
                table: "classrooms",
                columns: new[] { "SchoolYearId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_daily_journals_AuthorUserId",
                table: "daily_journals",
                column: "AuthorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_daily_journals_ClassroomId_SchoolDate",
                table: "daily_journals",
                columns: new[] { "ClassroomId", "SchoolDate" });

            migrationBuilder.CreateIndex(
                name: "IX_daily_journals_StudentId_SchoolDate",
                table: "daily_journals",
                columns: new[] { "StudentId", "SchoolDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_enrollment_applications_BirthCertificateFileId",
                table: "enrollment_applications",
                column: "BirthCertificateFileId");

            migrationBuilder.CreateIndex(
                name: "IX_enrollment_applications_GuardianUserId",
                table: "enrollment_applications",
                column: "GuardianUserId");

            migrationBuilder.CreateIndex(
                name: "IX_enrollment_applications_ReviewedById",
                table: "enrollment_applications",
                column: "ReviewedById");

            migrationBuilder.CreateIndex(
                name: "IX_enrollment_applications_SchoolYearId_Status_SubmittedAtUtc",
                table: "enrollment_applications",
                columns: new[] { "SchoolYearId", "Status", "SubmittedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_enrollment_applications_SubmittedById",
                table: "enrollment_applications",
                column: "SubmittedById");

            migrationBuilder.CreateIndex(
                name: "IX_fee_invoices_BillingMonth_ClassroomId_Status",
                table: "fee_invoices",
                columns: new[] { "BillingMonth", "ClassroomId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_fee_invoices_ClassroomId",
                table: "fee_invoices",
                column: "ClassroomId");

            migrationBuilder.CreateIndex(
                name: "IX_fee_invoices_Code",
                table: "fee_invoices",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_fee_invoices_FeeScheduleId",
                table: "fee_invoices",
                column: "FeeScheduleId");

            migrationBuilder.CreateIndex(
                name: "IX_fee_invoices_IssuedById",
                table: "fee_invoices",
                column: "IssuedById");

            migrationBuilder.CreateIndex(
                name: "IX_fee_invoices_StudentId_BillingMonth",
                table: "fee_invoices",
                columns: new[] { "StudentId", "BillingMonth" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_fee_schedules_AgeGroupId_EffectiveFromMonth",
                table: "fee_schedules",
                columns: new[] { "AgeGroupId", "EffectiveFromMonth" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_growth_assessments_GrowthReferenceId_Indicator",
                table: "growth_assessments",
                columns: new[] { "GrowthReferenceId", "Indicator" });

            migrationBuilder.CreateIndex(
                name: "IX_growth_records_RecordedById",
                table: "growth_records",
                column: "RecordedById");

            migrationBuilder.CreateIndex(
                name: "IX_growth_records_StudentId_MeasuredOn",
                table: "growth_records",
                columns: new[] { "StudentId", "MeasuredOn" });

            migrationBuilder.CreateIndex(
                name: "IX_growth_references_Version_Sex_Indicator_Axis_AxisValue",
                table: "growth_references",
                columns: new[] { "Version", "Sex", "Indicator", "Axis", "AxisValue" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_guardian_students_GuardianUserId",
                table: "guardian_students",
                column: "GuardianUserId");

            migrationBuilder.CreateIndex(
                name: "IX_health_records_RecordedById",
                table: "health_records",
                column: "RecordedById");

            migrationBuilder.CreateIndex(
                name: "IX_health_records_StudentId_ExaminedOn",
                table: "health_records",
                columns: new[] { "StudentId", "ExaminedOn" });

            migrationBuilder.CreateIndex(
                name: "IX_incident_minutes_RecordedById",
                table: "incident_minutes",
                column: "RecordedById");

            migrationBuilder.CreateIndex(
                name: "IX_incident_minutes_SignedDocumentFileId",
                table: "incident_minutes",
                column: "SignedDocumentFileId");

            migrationBuilder.CreateIndex(
                name: "IX_ingredient_movements_IngredientId_RecordedAtUtc",
                table: "ingredient_movements",
                columns: new[] { "IngredientId", "RecordedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ingredient_movements_RecordedById",
                table: "ingredient_movements",
                column: "RecordedById");

            migrationBuilder.CreateIndex(
                name: "IX_ingredients_Name",
                table: "ingredients",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_invoice_lines_FeeInvoiceId",
                table: "invoice_lines",
                column: "FeeInvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_invoice_lines_RefundMealRosterId_RefundStudentId",
                table: "invoice_lines",
                columns: new[] { "RefundMealRosterId", "RefundStudentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_journal_attachments_StoredFileId",
                table: "journal_attachments",
                column: "StoredFileId");

            migrationBuilder.CreateIndex(
                name: "IX_leave_requests_ReviewedById",
                table: "leave_requests",
                column: "ReviewedById");

            migrationBuilder.CreateIndex(
                name: "IX_leave_requests_StudentId_GuardianUserId",
                table: "leave_requests",
                columns: new[] { "StudentId", "GuardianUserId" });

            migrationBuilder.CreateIndex(
                name: "IX_leave_requests_StudentId_StartsOn_EndsOn",
                table: "leave_requests",
                columns: new[] { "StudentId", "StartsOn", "EndsOn" });

            migrationBuilder.CreateIndex(
                name: "IX_meal_roster_entries_AttendanceRecordId",
                table: "meal_roster_entries",
                column: "AttendanceRecordId");

            migrationBuilder.CreateIndex(
                name: "IX_meal_roster_entries_LeaveRequestId",
                table: "meal_roster_entries",
                column: "LeaveRequestId");

            migrationBuilder.CreateIndex(
                name: "IX_meal_roster_entries_StudentId",
                table: "meal_roster_entries",
                column: "StudentId");

            migrationBuilder.CreateIndex(
                name: "IX_meal_rosters_ClassroomId_SchoolDate",
                table: "meal_rosters",
                columns: new[] { "ClassroomId", "SchoolDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_meal_rosters_ClosedById",
                table: "meal_rosters",
                column: "ClosedById");

            migrationBuilder.CreateIndex(
                name: "IX_menu_portion_ingredients_IngredientId",
                table: "menu_portion_ingredients",
                column: "IngredientId");

            migrationBuilder.CreateIndex(
                name: "IX_menu_portions_WeeklyMenuId_ServesOn_Slot",
                table: "menu_portions",
                columns: new[] { "WeeklyMenuId", "ServesOn", "Slot" });

            migrationBuilder.CreateIndex(
                name: "IX_messages_RecipientId_ReadAtUtc_SentAtUtc",
                table: "messages",
                columns: new[] { "RecipientId", "ReadAtUtc", "SentAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_messages_SenderId",
                table: "messages",
                column: "SenderId");

            migrationBuilder.CreateIndex(
                name: "IX_messages_StudentId_SenderId_RecipientId_SentAtUtc",
                table: "messages",
                columns: new[] { "StudentId", "SenderId", "RecipientId", "SentAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_notifications_RecipientId_EventKey",
                table: "notifications",
                columns: new[] { "RecipientId", "EventKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_notifications_RecipientId_ReadAtUtc_CreatedAtUtc",
                table: "notifications",
                columns: new[] { "RecipientId", "ReadAtUtc", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_nutrition_targets_AgeGroupId_EffectiveFrom",
                table: "nutrition_targets",
                columns: new[] { "AgeGroupId", "EffectiveFrom" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_payments_BankReference",
                table: "payments",
                column: "BankReference",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_payments_ConfirmedById",
                table: "payments",
                column: "ConfirmedById");

            migrationBuilder.CreateIndex(
                name: "IX_payments_FeeInvoiceId",
                table: "payments",
                column: "FeeInvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_pickup_delegations_DelegateUserId",
                table: "pickup_delegations",
                column: "DelegateUserId");

            migrationBuilder.CreateIndex(
                name: "IX_pickup_delegations_PhotoFileId",
                table: "pickup_delegations",
                column: "PhotoFileId");

            migrationBuilder.CreateIndex(
                name: "IX_pickup_delegations_StudentId_GuardianUserId",
                table: "pickup_delegations",
                columns: new[] { "StudentId", "GuardianUserId" });

            migrationBuilder.CreateIndex(
                name: "IX_pickup_delegations_StudentId_ValidFromUtc_ValidUntilUtc",
                table: "pickup_delegations",
                columns: new[] { "StudentId", "ValidFromUtc", "ValidUntilUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_pickup_handovers_ConfirmedById",
                table: "pickup_handovers",
                column: "ConfirmedById");

            migrationBuilder.CreateIndex(
                name: "IX_pickup_handovers_PickupRequestId_AttendanceRecordId",
                table: "pickup_handovers",
                columns: new[] { "PickupRequestId", "AttendanceRecordId" });

            migrationBuilder.CreateIndex(
                name: "IX_pickup_requests_AttendanceRecordId",
                table: "pickup_requests",
                column: "AttendanceRecordId");

            migrationBuilder.CreateIndex(
                name: "IX_pickup_requests_PickupDelegationId",
                table: "pickup_requests",
                column: "PickupDelegationId");

            migrationBuilder.CreateIndex(
                name: "IX_pickup_requests_PickupSessionId_Status",
                table: "pickup_requests",
                columns: new[] { "PickupSessionId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_pickup_requests_RequestedById",
                table: "pickup_requests",
                column: "RequestedById");

            migrationBuilder.CreateIndex(
                name: "IX_pickup_requests_ReviewedById",
                table: "pickup_requests",
                column: "ReviewedById");

            migrationBuilder.CreateIndex(
                name: "IX_pickup_sessions_ClassroomId_SchoolDate",
                table: "pickup_sessions",
                columns: new[] { "ClassroomId", "SchoolDate" });

            migrationBuilder.CreateIndex(
                name: "IX_pickup_sessions_OpenedById",
                table: "pickup_sessions",
                column: "OpenedById");

            migrationBuilder.CreateIndex(
                name: "IX_pickup_sessions_TokenHash",
                table: "pickup_sessions",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_receipts_Code",
                table: "receipts",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_receipts_PaymentId",
                table: "receipts",
                column: "PaymentId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_role_claims_RoleId",
                table: "role_claims",
                column: "RoleId");

            migrationBuilder.CreateIndex(
                name: "RoleNameIndex",
                table: "roles",
                column: "NormalizedName",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_school_years_Code",
                table: "school_years",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_security_alerts_ClassroomId_RaisedAtUtc",
                table: "security_alerts",
                columns: new[] { "ClassroomId", "RaisedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_security_alerts_PickupRequestId",
                table: "security_alerts",
                column: "PickupRequestId");

            migrationBuilder.CreateIndex(
                name: "IX_security_alerts_RaisedById",
                table: "security_alerts",
                column: "RaisedById");

            migrationBuilder.CreateIndex(
                name: "IX_stored_files_StorageKey",
                table: "stored_files",
                column: "StorageKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_stored_files_UploadedById",
                table: "stored_files",
                column: "UploadedById");

            migrationBuilder.CreateIndex(
                name: "IX_student_allergies_RecordedById",
                table: "student_allergies",
                column: "RecordedById");

            migrationBuilder.CreateIndex(
                name: "IX_student_allergies_StudentId_Allergen",
                table: "student_allergies",
                columns: new[] { "StudentId", "Allergen" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_student_placements_ApprovedById",
                table: "student_placements",
                column: "ApprovedById");

            migrationBuilder.CreateIndex(
                name: "IX_student_placements_ClassroomId_StartsOn_EndsOn",
                table: "student_placements",
                columns: new[] { "ClassroomId", "StartsOn", "EndsOn" });

            migrationBuilder.CreateIndex(
                name: "IX_student_placements_StudentId_StartsOn",
                table: "student_placements",
                columns: new[] { "StudentId", "StartsOn" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_students_Code",
                table: "students",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_students_EnrollmentApplicationId",
                table: "students",
                column: "EnrollmentApplicationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_user_claims_UserId",
                table: "user_claims",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_user_logins_UserId",
                table: "user_logins",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_user_roles_RoleId",
                table: "user_roles",
                column: "RoleId");

            migrationBuilder.CreateIndex(
                name: "EmailIndex",
                table: "users",
                column: "NormalizedEmail");

            migrationBuilder.CreateIndex(
                name: "UserNameIndex",
                table: "users",
                column: "NormalizedUserName",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_vaccination_records_RecordedById",
                table: "vaccination_records",
                column: "RecordedById");

            migrationBuilder.CreateIndex(
                name: "IX_vaccination_records_StudentId_Vaccine_DoseNumber",
                table: "vaccination_records",
                columns: new[] { "StudentId", "Vaccine", "DoseNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_viewing_appointments_CameraRequestId_StartsAtUtc",
                table: "viewing_appointments",
                columns: new[] { "CameraRequestId", "StartsAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_viewing_appointments_ScheduledById",
                table: "viewing_appointments",
                column: "ScheduledById");

            migrationBuilder.CreateIndex(
                name: "IX_weekly_menus_AgeGroupId_WeekStartsOn",
                table: "weekly_menus",
                columns: new[] { "AgeGroupId", "WeekStartsOn" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_weekly_menus_CreatedById",
                table: "weekly_menus",
                column: "CreatedById");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "audit_events");

            migrationBuilder.DropTable(
                name: "camera_evidence");

            migrationBuilder.DropTable(
                name: "camera_export_jobs");

            migrationBuilder.DropTable(
                name: "class_assignments");

            migrationBuilder.DropTable(
                name: "growth_assessments");

            migrationBuilder.DropTable(
                name: "health_records");

            migrationBuilder.DropTable(
                name: "incident_minutes");

            migrationBuilder.DropTable(
                name: "ingredient_movements");

            migrationBuilder.DropTable(
                name: "invoice_lines");

            migrationBuilder.DropTable(
                name: "journal_attachments");

            migrationBuilder.DropTable(
                name: "menu_portion_ingredients");

            migrationBuilder.DropTable(
                name: "messages");

            migrationBuilder.DropTable(
                name: "notifications");

            migrationBuilder.DropTable(
                name: "nutrition_targets");

            migrationBuilder.DropTable(
                name: "pickup_handovers");

            migrationBuilder.DropTable(
                name: "receipts");

            migrationBuilder.DropTable(
                name: "role_claims");

            migrationBuilder.DropTable(
                name: "security_alerts");

            migrationBuilder.DropTable(
                name: "student_allergies");

            migrationBuilder.DropTable(
                name: "student_placements");

            migrationBuilder.DropTable(
                name: "user_claims");

            migrationBuilder.DropTable(
                name: "user_logins");

            migrationBuilder.DropTable(
                name: "user_roles");

            migrationBuilder.DropTable(
                name: "user_tokens");

            migrationBuilder.DropTable(
                name: "vaccination_records");

            migrationBuilder.DropTable(
                name: "viewing_appointments");

            migrationBuilder.DropTable(
                name: "growth_records");

            migrationBuilder.DropTable(
                name: "growth_references");

            migrationBuilder.DropTable(
                name: "meal_roster_entries");

            migrationBuilder.DropTable(
                name: "daily_journals");

            migrationBuilder.DropTable(
                name: "ingredients");

            migrationBuilder.DropTable(
                name: "menu_portions");

            migrationBuilder.DropTable(
                name: "payments");

            migrationBuilder.DropTable(
                name: "pickup_requests");

            migrationBuilder.DropTable(
                name: "roles");

            migrationBuilder.DropTable(
                name: "camera_requests");

            migrationBuilder.DropTable(
                name: "leave_requests");

            migrationBuilder.DropTable(
                name: "meal_rosters");

            migrationBuilder.DropTable(
                name: "weekly_menus");

            migrationBuilder.DropTable(
                name: "fee_invoices");

            migrationBuilder.DropTable(
                name: "attendance_records");

            migrationBuilder.DropTable(
                name: "pickup_delegations");

            migrationBuilder.DropTable(
                name: "pickup_sessions");

            migrationBuilder.DropTable(
                name: "camera_devices");

            migrationBuilder.DropTable(
                name: "fee_schedules");

            migrationBuilder.DropTable(
                name: "guardian_students");

            migrationBuilder.DropTable(
                name: "classrooms");

            migrationBuilder.DropTable(
                name: "students");

            migrationBuilder.DropTable(
                name: "age_groups");

            migrationBuilder.DropTable(
                name: "enrollment_applications");

            migrationBuilder.DropTable(
                name: "school_years");

            migrationBuilder.DropTable(
                name: "stored_files");

            migrationBuilder.DropTable(
                name: "users");
        }
    }
}
