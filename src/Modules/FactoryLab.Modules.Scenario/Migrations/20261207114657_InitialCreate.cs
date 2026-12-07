using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FactoryLab.Modules.Scenario.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "scenario");

            migrationBuilder.CreateTable(
                name: "scenarios",
                schema: "scenario",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    duration_seconds = table.Column<int>(type: "integer", nullable: false),
                    seed = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_scenarios", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "scenario_steps",
                schema: "scenario",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    scenario_id = table.Column<Guid>(type: "uuid", nullable: false),
                    order = table.Column<int>(type: "integer", nullable: false),
                    at_seconds = table.Column<int>(type: "integer", nullable: false),
                    device_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    action = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    duration_seconds = table.Column<int>(type: "integer", nullable: true),
                    count = table.Column<int>(type: "integer", nullable: true),
                    field = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    magnitude = table.Column<double>(type: "double precision", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_scenario_steps", x => x.id);
                    table.ForeignKey(
                        name: "fk_scenario_steps_scenarios_scenario_id",
                        column: x => x.scenario_id,
                        principalSchema: "scenario",
                        principalTable: "scenarios",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_scenario_steps_device_code",
                schema: "scenario",
                table: "scenario_steps",
                column: "device_code");

            migrationBuilder.CreateIndex(
                name: "ix_scenario_steps_scenario_id_order",
                schema: "scenario",
                table: "scenario_steps",
                columns: new[] { "scenario_id", "order" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_scenarios_name",
                schema: "scenario",
                table: "scenarios",
                column: "name",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "scenario_steps",
                schema: "scenario");

            migrationBuilder.DropTable(
                name: "scenarios",
                schema: "scenario");
        }
    }
}
