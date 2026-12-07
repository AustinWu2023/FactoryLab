using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FactoryLab.Modules.Device.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "device");

            migrationBuilder.CreateTable(
                name: "devices",
                schema: "device",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    template_version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_devices", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "device_configs",
                schema: "device",
                columns: table => new
                {
                    device_id = table.Column<Guid>(type: "uuid", nullable: false),
                    publish_interval_ms = table.Column<int>(type: "integer", nullable: false),
                    topic_template = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    qos = table.Column<int>(type: "integer", nullable: false),
                    cycle_time_ms = table.Column<int>(type: "integer", nullable: false),
                    parts_per_cycle = table.Column<int>(type: "integer", nullable: false),
                    target_part_count = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_device_configs", x => x.device_id);
                    table.ForeignKey(
                        name: "fk_device_configs_devices_device_id",
                        column: x => x.device_id,
                        principalSchema: "device",
                        principalTable: "devices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_devices_factory_id_code",
                schema: "device",
                table: "devices",
                columns: new[] { "factory_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_devices_station_id",
                schema: "device",
                table: "devices",
                column: "station_id");

            migrationBuilder.CreateIndex(
                name: "ix_devices_template_version_id",
                schema: "device",
                table: "devices",
                column: "template_version_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "device_configs",
                schema: "device");

            migrationBuilder.DropTable(
                name: "devices",
                schema: "device");
        }
    }
}
