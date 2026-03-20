using System.Data.SQLite;
using System.IO;

namespace AppDataMigrator
{
    public class MigrationState
    {
        public string SourcePath { get; set; }
        public string TargetPath { get; set; }
        public DateTime LastModified { get; set; }
        public long FileSize { get; set; }
        public string Checksum { get; set; }
        public int Status { get; set; } // 0=未迁移，1=成功，2=失败
        public int RetryCount { get; set; }
    }

    public class StateManager
    {
        private string dbPath;

        public StateManager(Config config)
        {
            dbPath = Path.Combine(config.TargetBasePath, "migration_state.db");
            InitializeDatabase();
        }

        private void InitializeDatabase()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dbPath));

            using var conn = new SQLiteConnection($"Data Source={dbPath}");
            conn.Open();

            var createTable = @"CREATE TABLE IF NOT EXISTS MigrationState (
                SourcePath TEXT PRIMARY KEY,
                TargetPath TEXT,
                LastModified DATETIME,
                FileSize BIGINT,
                Checksum TEXT,
                Status INTEGER,
                RetryCount INTEGER
            )";

            using var cmd = new SQLiteCommand(createTable, conn);
            cmd.ExecuteNonQuery();
        }

        public void SaveState(MigrationState state)
        {
            using var conn = new SQLiteConnection($"Data Source={dbPath}");
            conn.Open();

            var query = @"INSERT OR REPLACE INTO MigrationState 
                (SourcePath, TargetPath, LastModified, FileSize, Checksum, Status, RetryCount) 
                VALUES (@SourcePath, @TargetPath, @LastModified, @FileSize, @Checksum, @Status, @RetryCount)";

            using var cmd = new SQLiteCommand(query, conn);
            cmd.Parameters.AddWithValue("@SourcePath", state.SourcePath);
            cmd.Parameters.AddWithValue("@TargetPath", state.TargetPath);
            cmd.Parameters.AddWithValue("@LastModified", state.LastModified);
            cmd.Parameters.AddWithValue("@FileSize", state.FileSize);
            cmd.Parameters.AddWithValue("@Checksum", state.Checksum);
            cmd.Parameters.AddWithValue("@Status", state.Status);
            cmd.Parameters.AddWithValue("@RetryCount", state.RetryCount);
            cmd.ExecuteNonQuery();
        }

        public MigrationState GetState(string sourcePath)
        {
            using var conn = new SQLiteConnection($"Data Source={dbPath}");
            conn.Open();

            var query = "SELECT * FROM MigrationState WHERE SourcePath = @SourcePath";
            using var cmd = new SQLiteCommand(query, conn);
            cmd.Parameters.AddWithValue("@SourcePath", sourcePath);

            using var reader = cmd.ExecuteReader();
            if (reader.Read())
            {
                return new MigrationState
                {
                    SourcePath = reader["SourcePath"] as string,
                    TargetPath = reader["TargetPath"] as string,
                    LastModified = Convert.ToDateTime(reader["LastModified"]),
                    FileSize = Convert.ToInt64(reader["FileSize"]),
                    Checksum = reader["Checksum"] as string,
                    Status = Convert.ToInt32(reader["Status"]),
                    RetryCount = Convert.ToInt32(reader["RetryCount"])
                };
            }
            return null;
        }

        public List<MigrationState> GetAllStates()
        {
            var states = new List<MigrationState>();
            using var conn = new SQLiteConnection($"Data Source={dbPath}");
            conn.Open();

            var query = "SELECT * FROM MigrationState";
            using var cmd = new SQLiteCommand(query, conn);
            using var reader = cmd.ExecuteReader();

            while (reader.Read())
            {
                states.Add(new MigrationState
                {
                    SourcePath = reader["SourcePath"] as string,
                    TargetPath = reader["TargetPath"] as string,
                    LastModified = Convert.ToDateTime(reader["LastModified"]),
                    FileSize = Convert.ToInt64(reader["FileSize"]),
                    Checksum = reader["Checksum"] as string,
                    Status = Convert.ToInt32(reader["Status"]),
                    RetryCount = Convert.ToInt32(reader["RetryCount"])
                });
            }
            return states;
        }
    }
}