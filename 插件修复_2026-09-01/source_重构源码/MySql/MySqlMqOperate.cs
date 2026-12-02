using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MySqlConnector;
using Snet.Core.@abstract;
using Snet.Model.data;
using Snet.Model.@interface;

namespace Snet.MySql;

public class MySqlMqOperate : MqAbstract<MySqlMqOperate, MySqlMqData.Basics>, IMq, IOn, IOff, IProducer, IConsumer, IEvent, IStatus, IArgs, IInstance, ILog, ILanguage, IClone, IDisposable, IAsyncDisposable
{
	private string? _connectionString;

	private string? _database;

	private bool _isOpen;

	private readonly ConcurrentDictionary<string, HashSet<string>> _tableColumns = new ConcurrentDictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

	private readonly SemaphoreSlim _ddlLock = new SemaphoreSlim(1, 1);

	protected override string CN => "MySQL 上报转发";

	protected override string CD => "把采集数据转发/上报写入 MySQL，支持自动建库、建表、加列";

	public MySqlMqOperate()
	{
	}

	public MySqlMqOperate(MySqlMqData.Basics basics)
		: base(basics)
	{
	}

	public override async Task<OperateResult> OnAsync(CancellationToken token = default(CancellationToken))
	{
		await BegOperateAsync(token, "OnAsync");
		try
		{
			if ((await GetStatusAsync(token)).GetDetails(out string message))
			{
				return await EndOperateAsync(status: false, message, token, null, logOutput: true, consoleOutput: true, default(CancellationToken), "C:\\Users\\Administrator\\Desktop\\数采demo\\Plug_in\\Snet.MySql\\MySqlMqOperate.cs", "OnAsync", 47);
			}
			if (string.IsNullOrWhiteSpace(base.basics.Server))
			{
				return await EndOperateAsync(status: false, "服务器地址不能为空", token, null, logOutput: true, consoleOutput: true, default(CancellationToken), "C:\\Users\\Administrator\\Desktop\\数采demo\\Plug_in\\Snet.MySql\\MySqlMqOperate.cs", "OnAsync", 50);
			}
			_database = (string.IsNullOrWhiteSpace(base.basics.Database) ? "tomato" : base.basics.Database.Trim());
			string connectionString = BuildConnectionString(null);
			if (base.basics.AutoCreateDatabase)
			{
				await using MySqlConnection conn = new MySqlConnection(connectionString);
				await conn.OpenAsync(token);
				await using MySqlCommand cmd = conn.CreateCommand();
				cmd.CommandText = "CREATE DATABASE IF NOT EXISTS " + QuoteIdentifier(_database) + " DEFAULT CHARACTER SET utf8mb4 COLLATE utf8mb4_general_ci";
				await cmd.ExecuteNonQueryAsync(token);
			}
			_connectionString = BuildConnectionString(_database);
			await using (MySqlConnection conn = new MySqlConnection(_connectionString))
			{
				await conn.OpenAsync(token);
			}
			_isOpen = true;
			return await EndOperateAsync(status: true, null, null, null, logOutput: true, consoleOutput: true, token, "C:\\Users\\Administrator\\Desktop\\数采demo\\Plug_in\\Snet.MySql\\MySqlMqOperate.cs", "OnAsync", 73);
		}
		catch (Exception ex)
		{
			await OffAsync(hardClose: true, token);
			return await EndOperateAsync(status: false, ex.Message, null, ex, logOutput: true, consoleOutput: true, token, "C:\\Users\\Administrator\\Desktop\\数采demo\\Plug_in\\Snet.MySql\\MySqlMqOperate.cs", "OnAsync", 78);
		}
	}

	public override async Task<OperateResult> OffAsync(bool hardClose = false, CancellationToken token = default(CancellationToken))
	{
		await BegOperateAsync(token, "OffAsync");
		try
		{
			if (!hardClose && !(await GetStatusAsync(token)).GetDetails(out string message))
			{
				return await EndOperateAsync(status: false, message, token, null, logOutput: true, consoleOutput: true, default(CancellationToken), "C:\\Users\\Administrator\\Desktop\\数采demo\\Plug_in\\Snet.MySql\\MySqlMqOperate.cs", "OffAsync", 92);
			}
			_isOpen = false;
			_connectionString = null;
			_database = null;
			_tableColumns.Clear();
			return await EndOperateAsync(status: true, null, null, null, logOutput: true, consoleOutput: true, token, "C:\\Users\\Administrator\\Desktop\\数采demo\\Plug_in\\Snet.MySql\\MySqlMqOperate.cs", "OffAsync", 99);
		}
		catch (Exception ex)
		{
			return await EndOperateAsync(status: false, ex.Message, null, ex, logOutput: true, consoleOutput: true, token, "C:\\Users\\Administrator\\Desktop\\数采demo\\Plug_in\\Snet.MySql\\MySqlMqOperate.cs", "OffAsync", 103);
		}
	}

	public override async Task<OperateResult> GetStatusAsync(CancellationToken token = default(CancellationToken))
	{
		await BegOperateAsync(token, "GetStatusAsync");
		return await EndOperateAsync(_isOpen, null, null, null, logOutput: false, consoleOutput: true, token, "C:\\Users\\Administrator\\Desktop\\数采demo\\Plug_in\\Snet.MySql\\MySqlMqOperate.cs", "GetStatusAsync", 111);
	}

	public override async Task<OperateResult> ProduceAsync(string topic, byte[] content, CancellationToken token = default(CancellationToken))
	{
		await BegOperateAsync(token, "ProduceAsync");
		try
		{
			if (!(await GetStatusAsync(token)).GetDetails(out string message))
			{
				return await EndOperateAsync(status: false, message, token, null, logOutput: true, consoleOutput: true, default(CancellationToken), "C:\\Users\\Administrator\\Desktop\\数采demo\\Plug_in\\Snet.MySql\\MySqlMqOperate.cs", "ProduceAsync", 122);
			}
			if (string.IsNullOrWhiteSpace(_connectionString))
			{
				return await EndOperateAsync(status: false, "数据库连接未初始化", token, null, logOutput: true, consoleOutput: true, default(CancellationToken), "C:\\Users\\Administrator\\Desktop\\数采demo\\Plug_in\\Snet.MySql\\MySqlMqOperate.cs", "ProduceAsync", 125);
			}
			string tableName = ResolveTableName(topic);
			if (string.IsNullOrWhiteSpace(tableName))
			{
				return await EndOperateAsync(status: false, "topic 为空，无法确定表名", token, null, logOutput: true, consoleOutput: true, default(CancellationToken), "C:\\Users\\Administrator\\Desktop\\数采demo\\Plug_in\\Snet.MySql\\MySqlMqOperate.cs", "ProduceAsync", 130);
			}
			string json = Encoding.UTF8.GetString(content);
			List<Dictionary<string, object?>> rows = ParseContent(json);
			if (rows.Count == 0)
			{
				return await EndOperateAsync(status: false, "内容为空，无可写入数据", token, null, logOutput: true, consoleOutput: true, default(CancellationToken), "C:\\Users\\Administrator\\Desktop\\数采demo\\Plug_in\\Snet.MySql\\MySqlMqOperate.cs", "ProduceAsync", 136);
			}
			await _ddlLock.WaitAsync(token);
			try
			{
				await using MySqlConnection conn = new MySqlConnection(_connectionString);
				await conn.OpenAsync(token);
				await EnsureSchemaAsync(conn, tableName, rows, token);
			}
			finally
			{
				_ddlLock.Release();
			}
			int inserted;
			await using (MySqlConnection conn = new MySqlConnection(_connectionString))
			{
				await conn.OpenAsync(token);
				inserted = await InsertRowsAsync(conn, tableName, rows, token);
			}
			return await EndOperateAsync(status: true, $"已写入 {inserted} 行", inserted, null, logOutput: true, consoleOutput: true, token, "C:\\Users\\Administrator\\Desktop\\数采demo\\Plug_in\\Snet.MySql\\MySqlMqOperate.cs", "ProduceAsync", 159);
		}
		catch (Exception ex)
		{
			return await EndOperateAsync(status: false, ex.Message, null, ex, logOutput: true, consoleOutput: true, token, "C:\\Users\\Administrator\\Desktop\\数采demo\\Plug_in\\Snet.MySql\\MySqlMqOperate.cs", "ProduceAsync", 163);
		}
	}

	public override async Task<OperateResult> ConsumeAsync(string topic, CancellationToken token = default(CancellationToken))
	{
		await BegOperateAsync(token, "ConsumeAsync");
		try
		{
			if (!(await GetStatusAsync(token)).GetDetails(out string message))
			{
				return await EndOperateAsync(status: false, message, token, null, logOutput: true, consoleOutput: true, default(CancellationToken), "C:\\Users\\Administrator\\Desktop\\数采demo\\Plug_in\\Snet.MySql\\MySqlMqOperate.cs", "ConsumeAsync", 175);
			}
			return await EndOperateAsync(status: true, "本插件仅支持写入上报，不支持消费读取", token, null, logOutput: true, consoleOutput: true, default(CancellationToken), "C:\\Users\\Administrator\\Desktop\\数采demo\\Plug_in\\Snet.MySql\\MySqlMqOperate.cs", "ConsumeAsync", 177);
		}
		catch (Exception ex)
		{
			return await EndOperateAsync(status: false, ex.Message, null, ex, logOutput: true, consoleOutput: true, token, "C:\\Users\\Administrator\\Desktop\\数采demo\\Plug_in\\Snet.MySql\\MySqlMqOperate.cs", "ConsumeAsync", 181);
		}
	}

	public override async Task<OperateResult> UnConsumeAsync(string topic, CancellationToken token = default(CancellationToken))
	{
		await BegOperateAsync(token, "UnConsumeAsync");
		try
		{
			if (!(await GetStatusAsync(token)).GetDetails(out string message))
			{
				return await EndOperateAsync(status: false, message, token, null, logOutput: true, consoleOutput: true, default(CancellationToken), "C:\\Users\\Administrator\\Desktop\\数采demo\\Plug_in\\Snet.MySql\\MySqlMqOperate.cs", "UnConsumeAsync", 193);
			}
			return await EndOperateAsync(status: true, null, null, null, logOutput: true, consoleOutput: true, token, "C:\\Users\\Administrator\\Desktop\\数采demo\\Plug_in\\Snet.MySql\\MySqlMqOperate.cs", "UnConsumeAsync", 195);
		}
		catch (Exception ex)
		{
			return await EndOperateAsync(status: false, ex.Message, null, ex, logOutput: true, consoleOutput: true, token, "C:\\Users\\Administrator\\Desktop\\数采demo\\Plug_in\\Snet.MySql\\MySqlMqOperate.cs", "UnConsumeAsync", 199);
		}
	}

	private string BuildConnectionString(string? database)
	{
		MySqlConnectionStringBuilder mySqlConnectionStringBuilder = new MySqlConnectionStringBuilder
		{
			Server = base.basics.Server,
			Port = (uint)base.basics.Port,
			UserID = base.basics.UserId,
			Password = base.basics.Password,
			ConnectionTimeout = (uint)base.basics.ConnectionTimeout,
			CharacterSet = "utf8mb4"
		};
		if (!string.IsNullOrWhiteSpace(database))
		{
			mySqlConnectionStringBuilder.Database = database;
		}
		return mySqlConnectionStringBuilder.ConnectionString;
	}

	private string ResolveTableName(string? topic)
	{
		if (string.IsNullOrWhiteSpace(topic))
		{
			return "";
		}
		StringBuilder stringBuilder = new StringBuilder();
		string text = topic.Trim();
		foreach (char c in text)
		{
			stringBuilder.Append((char.IsLetterOrDigit(c) || c == '_') ? c : '_');
		}
		string text2 = stringBuilder.ToString().Trim('_');
		if (string.IsNullOrWhiteSpace(text2))
		{
			return "";
		}
		string text3 = (base.basics.TablePrefix ?? "").Trim();
		if (!string.IsNullOrWhiteSpace(text3))
		{
			return text3 + text2;
		}
		return text2;
	}

	private static List<Dictionary<string, object?>> ParseContent(string json)
	{
		List<Dictionary<string, object>> list = new List<Dictionary<string, object>>();
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(json);
			JsonElement rootElement = jsonDocument.RootElement;
			switch (rootElement.ValueKind)
			{
			case JsonValueKind.Object:
				list.Add(ElementToRow(rootElement));
				break;
			case JsonValueKind.Array:
				foreach (JsonElement item in rootElement.EnumerateArray())
				{
					list.Add((item.ValueKind == JsonValueKind.Object) ? ElementToRow(item) : new Dictionary<string, object> { ["value"] = ElementToValue(item) });
				}
				break;
			default:
				list.Add(new Dictionary<string, object> { ["value"] = ElementToValue(rootElement) });
				break;
			}
		}
		catch (JsonException)
		{
			list.Add(new Dictionary<string, object> { ["value"] = json });
		}
		return list;
	}

	private static Dictionary<string, object?> ElementToRow(JsonElement element)
	{
		Dictionary<string, object> dictionary = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
		foreach (JsonProperty item in element.EnumerateObject())
		{
			dictionary[item.Name] = ElementToValue(item.Value);
		}
		return dictionary;
	}

	private static object? ElementToValue(JsonElement element)
	{
		switch (element.ValueKind)
		{
		case JsonValueKind.Undefined:
		case JsonValueKind.Null:
			return null;
		case JsonValueKind.True:
			return true;
		case JsonValueKind.False:
			return false;
		case JsonValueKind.String:
			return element.GetString();
		case JsonValueKind.Number:
		{
			long value;
			return element.TryGetInt64(out value) ? ((double)value) : element.GetDouble();
		}
		default:
			return element.GetRawText();
		}
	}

	private async Task EnsureSchemaAsync(MySqlConnection conn, string tableName, List<Dictionary<string, object?>> rows, CancellationToken token)
	{
		if (base.basics.AutoCreateTable)
		{
			await using MySqlCommand cmd = conn.CreateCommand();
			cmd.CommandText = "CREATE TABLE IF NOT EXISTS " + QuoteIdentifier(tableName) + " (\n  `id` BIGINT NOT NULL AUTO_INCREMENT,\n  `time` DATETIME(3) NOT NULL DEFAULT CURRENT_TIMESTAMP(3),\n  PRIMARY KEY (`id`),\n  KEY `idx_time` (`time`)\n) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4";
			await cmd.ExecuteNonQueryAsync(token);
		}
		if (!base.basics.AutoAddColumn)
		{
			return;
		}
		if (!_tableColumns.TryGetValue(tableName, out HashSet<string> known))
		{
			known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "id", "time" };
			await using (MySqlCommand cmd = conn.CreateCommand())
			{
				cmd.CommandText = "SHOW COLUMNS FROM " + QuoteIdentifier(tableName);
				await using MySqlDataReader reader = await cmd.ExecuteReaderAsync(token);
				while (await reader.ReadAsync(token))
				{
					known.Add(reader.GetString(0));
				}
			}
			_tableColumns[tableName] = known;
		}
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (Dictionary<string, object> row in rows)
		{
			foreach (KeyValuePair<string, object> item in row)
			{
				if (!item.Key.Equals("id", StringComparison.OrdinalIgnoreCase) && !known.Contains(item.Key))
				{
					hashSet.Add(item.Key);
				}
			}
		}
		foreach (string item2 in hashSet)
		{
			known.Add(item2);
			object value = null;
			foreach (Dictionary<string, object> row2 in rows)
			{
				foreach (KeyValuePair<string, object> item3 in row2)
				{
					if (string.Equals(item3.Key, item2, StringComparison.OrdinalIgnoreCase) && item3.Value != null)
					{
						value = item3.Value;
						break;
					}
				}
			}
			string mySqlType = GetMySqlType(value);
			await using MySqlCommand cmd = conn.CreateCommand();
			cmd.CommandText = $"ALTER TABLE {QuoteIdentifier(tableName)} ADD COLUMN {QuoteIdentifier(item2)} {mySqlType} NULL";
			try
			{
				await cmd.ExecuteNonQueryAsync(token);
			}
			catch (MySqlException ex) when (ex.Number == 1060)
			{
			}
		}
	}

	private static string GetMySqlType(object? value)
	{
		if (!(value is bool))
		{
			if (!(value is long) && !(value is int) && !(value is short) && !(value is sbyte) && !(value is ulong) && !(value is uint) && !(value is ushort) && !(value is byte))
			{
				if (!(value is double) && !(value is float) && !(value is decimal))
				{
					if (value is string text)
					{
						if (text.Length > 255)
						{
							return "TEXT";
						}
						return "VARCHAR(255)";
					}
					return "TEXT";
				}
				return "DOUBLE";
			}
			return "BIGINT";
		}
		return "TINYINT(1)";
	}

	private static async Task<int> InsertRowsAsync(MySqlConnection conn, string tableName, List<Dictionary<string, object?>> rows, CancellationToken token)
	{
		int inserted = 0;
		foreach (Dictionary<string, object> row in rows)
		{
			List<string> list = new List<string>();
			List<object> list2 = new List<object>();
			foreach (KeyValuePair<string, object> item in row)
			{
				if (!item.Key.Equals("id", StringComparison.OrdinalIgnoreCase))
				{
					list.Add(QuoteIdentifier(item.Key));
					list2.Add(item.Value);
				}
			}
			if (list.Count == 0)
			{
				continue;
			}
			string[] array = new string[list.Count];
			for (int i = 0; i < list.Count; i++)
			{
				array[i] = $"@p{i}";
			}
			string commandText = $"INSERT INTO {QuoteIdentifier(tableName)} ({string.Join(", ", list)}) VALUES ({string.Join(", ", array)})";
			await using MySqlCommand cmd = conn.CreateCommand();
			cmd.CommandText = commandText;
			for (int j = 0; j < list2.Count; j++)
			{
				cmd.Parameters.Add(new MySqlParameter($"p{j}", list2[j] ?? DBNull.Value));
			}
			int num = inserted;
			inserted = num + await cmd.ExecuteNonQueryAsync(token);
		}
		return inserted;
	}

	private static string QuoteIdentifier(string name)
	{
		return "`" + name.Replace("`", "``") + "`";
	}
}
