using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AlAmalBusiness.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AiTeamMarketResearch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "LastDiscoveryAt",
                table: "AiTeamSettings",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "FoundByAi",
                table: "AiCompetitors",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "FoundReason",
                table: "AiCompetitors",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LastDiscoveryAt",
                table: "AiTeamSettings");

            migrationBuilder.DropColumn(
                name: "FoundByAi",
                table: "AiCompetitors");

            migrationBuilder.DropColumn(
                name: "FoundReason",
                table: "AiCompetitors");
        }
    }
}
