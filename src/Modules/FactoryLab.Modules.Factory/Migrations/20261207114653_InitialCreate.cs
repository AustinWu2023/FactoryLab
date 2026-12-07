using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FactoryLab.Modules.Factory.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "factory");

            migrationBuilder.CreateTable(
                name: "factories",
                schema: "factory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_factories", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "production_lines",
                schema: "factory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_production_lines", x => x.id);
                    table.ForeignKey(
                        name: "fk_production_lines_factories_factory_id",
                        column: x => x.factory_id,
                        principalSchema: "factory",
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stations",
                schema: "factory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stations", x => x.id);
                    table.ForeignKey(
                        name: "fk_stations_production_lines_line_id",
                        column: x => x.line_id,
                        principalSchema: "factory",
                        principalTable: "production_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_factories_code",
                schema: "factory",
                table: "factories",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_production_lines_factory_id_code",
                schema: "factory",
                table: "production_lines",
                columns: new[] { "factory_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stations_line_id_code",
                schema: "factory",
                table: "stations",
                columns: new[] { "line_id", "code" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "stations",
                schema: "factory");

            migrationBuilder.DropTable(
                name: "production_lines",
                schema: "factory");

            migrationBuilder.DropTable(
                name: "factories",
                schema: "factory");
        }
    }
}
