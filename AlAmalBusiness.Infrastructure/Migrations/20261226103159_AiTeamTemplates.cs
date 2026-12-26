using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AlAmalBusiness.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AiTeamTemplates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "TemplateId",
                table: "AiPosts",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AiTemplates",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Key = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Bytes = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    HasLogo = table.Column<bool>(type: "bit", nullable: false),
                    IsDefault = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    Source = table.Column<int>(type: "int", nullable: false),
                    ParentId = table.Column<int>(type: "int", nullable: true),
                    Prompt = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    CreatedById = table.Column<string>(type: "nvarchar(450)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiTemplates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AiTemplates_AspNetUsers_CreatedById",
                        column: x => x.CreatedById,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AiPosts_TemplateId",
                table: "AiPosts",
                column: "TemplateId");

            migrationBuilder.CreateIndex(
                name: "IX_AiTemplates_CreatedById",
                table: "AiTemplates",
                column: "CreatedById");

            migrationBuilder.CreateIndex(
                name: "IX_AiTemplates_Key",
                table: "AiTemplates",
                column: "Key",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_AiPosts_AiTemplates_TemplateId",
                table: "AiPosts",
                column: "TemplateId",
                principalTable: "AiTemplates",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AiPosts_AiTemplates_TemplateId",
                table: "AiPosts");

            migrationBuilder.DropTable(
                name: "AiTemplates");

            migrationBuilder.DropIndex(
                name: "IX_AiPosts_TemplateId",
                table: "AiPosts");

            migrationBuilder.DropColumn(
                name: "TemplateId",
                table: "AiPosts");
        }
    }
}
