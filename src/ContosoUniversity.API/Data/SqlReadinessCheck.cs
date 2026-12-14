using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ContosoUniversity.API.Data
{
    internal sealed class SqlReadinessCheck : IHealthCheck
    {
        private readonly string _connectionString;

        public SqlReadinessCheck(string connectionString)
        {
            _connectionString = new SqlConnectionStringBuilder(connectionString)
            {
                ConnectRetryCount = 0,
                ConnectTimeout = 2
            }.ConnectionString;
        }

        public async Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context, CancellationToken cancellationToken = default)
        {
            try
            {
                await using var connection = new SqlConnection(_connectionString);
                await connection.OpenAsync(cancellationToken);
                await using var command = connection.CreateCommand();
                command.CommandText = "SELECT TOP (1) 1 FROM tbl_Student; SELECT TOP (1) 1 FROM tbl_Instructor; SELECT TOP (1) 1 FROM tbl_Department; SELECT TOP (1) 1 FROM tbl_Course; SELECT TOP (1) 1 FROM tbl_StudentCourse;";
                command.CommandTimeout = 2;
                await command.ExecuteScalarAsync(cancellationToken);
                return HealthCheckResult.Healthy();
            }
            catch (SqlException)
            {
                return HealthCheckResult.Unhealthy();
            }
        }
    }
}
