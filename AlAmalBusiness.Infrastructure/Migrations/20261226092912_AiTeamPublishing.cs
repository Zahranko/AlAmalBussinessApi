using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AlAmalBusiness.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AiTeamPublishing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FacebookPermalink",
                table: "AiPosts",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FacebookPostId",
                table: "AiPosts",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ImageKey",
                table: "AiPosts",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InstagramMediaId",
                table: "AiPosts",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InstagramPermalink",
                table: "AiPosts",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PublishError",
                table: "AiPosts",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PublishTo",
                table: "AiPosts",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PublishedAt",
                table: "AiPosts",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ScheduledFor",
                table: "AiPosts",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AiPostImages",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Key = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PostId = table.Column<int>(type: "int", nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Bytes = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    Prompt = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiPostImages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AiPostImages_AiPosts_PostId",
                        column: x => x.PostId,
                        principalTable: "AiPosts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AiPosts_Status_ScheduledFor",
                table: "AiPosts",
                columns: new[] { "Status", "ScheduledFor" });

            migrationBuilder.CreateIndex(
                name: "IX_AiPostImages_Key",
                table: "AiPostImages",
                column: "Key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AiPostImages_PostId",
                table: "AiPostImages",
                column: "PostId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AiPostImages");

            migrationBuilder.DropIndex(
                name: "IX_AiPosts_Status_ScheduledFor",
                table: "AiPosts");

            migrationBuilder.DropColumn(
                name: "FacebookPermalink",
                table: "AiPosts");

            migrationBuilder.DropColumn(
                name: "FacebookPostId",
                table: "AiPosts");

            migrationBuilder.DropColumn(
                name: "ImageKey",
                table: "AiPosts");

            migrationBuilder.DropColumn(
                name: "InstagramMediaId",
                table: "AiPosts");

            migrationBuilder.DropColumn(
                name: "InstagramPermalink",
                table: "AiPosts");

            migrationBuilder.DropColumn(
                name: "PublishError",
                table: "AiPosts");

            migrationBuilder.DropColumn(
                name: "PublishTo",
                table: "AiPosts");

            migrationBuilder.DropColumn(
                name: "PublishedAt",
                table: "AiPosts");

            migrationBuilder.DropColumn(
                name: "ScheduledFor",
                table: "AiPosts");
        }
    }
}
