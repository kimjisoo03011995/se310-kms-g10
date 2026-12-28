using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kms.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class MenuReviewAndStudentSubstitutions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "SubmittedAtUtc",
                table: "weekly_menus",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "menu_student_substitutions",
                columns: table => new
                {
                    MenuPortionId = table.Column<long>(type: "bigint", nullable: false),
                    StudentId = table.Column<long>(type: "bigint", nullable: false),
                    DishName = table.Column<string>(type: "varchar(120)", maxLength: 120, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_menu_student_substitutions", x => new { x.MenuPortionId, x.StudentId });
                    table.ForeignKey(
                        name: "FK_menu_student_substitutions_menu_portions_MenuPortionId",
                        column: x => x.MenuPortionId,
                        principalTable: "menu_portions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_menu_student_substitutions_students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_menu_student_substitutions_StudentId",
                table: "menu_student_substitutions",
                column: "StudentId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "menu_student_substitutions");

            migrationBuilder.DropColumn(
                name: "SubmittedAtUtc",
                table: "weekly_menus");
        }
    }
}
