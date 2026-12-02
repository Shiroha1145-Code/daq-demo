using System;
using System.ComponentModel;
using Snet.Model.attribute;
using Snet.Model.data;

namespace Snet.MySql;

public class MySqlMqData
{
	public class Basics
	{
		[Category("基础数据")]
		[Description("唯一标识符")]
		public string SN { get; set; } = Guid.NewGuid().ToString("N").ToUpper();

		[Category("连接参数")]
		[Description("服务器地址")]
		[Display(true, true, true, ParamModel.dataCate.text)]
		public string Server { get; set; } = "127.0.0.1";

		[Category("连接参数")]
		[Description("端口")]
		[Display(true, true, true, ParamModel.dataCate.unmber)]
		public int Port { get; set; } = 3306;

		[Category("连接参数")]
		[Description("用户名")]
		[Display(true, true, true, ParamModel.dataCate.text)]
		public string UserId { get; set; } = "root";

		[Category("连接参数")]
		[Description("密码")]
		[Display(true, true, true, ParamModel.dataCate.text)]
		public string Password { get; set; } = "";

		[Category("连接参数")]
		[Description("数据库名")]
		[Display(true, true, true, ParamModel.dataCate.text)]
		public string Database { get; set; } = "tomato";

		[Category("连接参数")]
		[Description("连接超时（秒）")]
		[Display(true, true, true, ParamModel.dataCate.unmber)]
		public int ConnectionTimeout { get; set; } = 10;

		[Category("表管理")]
		[Description("数据库不存在时自动创建")]
		[Display(true, true, true, ParamModel.dataCate.radio)]
		public bool AutoCreateDatabase { get; set; } = true;

		[Category("表管理")]
		[Description("表不存在时自动创建（topic 作为表名）")]
		[Display(true, true, true, ParamModel.dataCate.radio)]
		public bool AutoCreateTable { get; set; } = true;

		[Category("表管理")]
		[Description("列不存在时自动添加")]
		[Display(true, true, true, ParamModel.dataCate.radio)]
		public bool AutoAddColumn { get; set; } = true;

		[Category("表管理")]
		[Description("表名前缀")]
		[Display(true, true, true, ParamModel.dataCate.text)]
		public string? TablePrefix { get; set; } = "";
	}
}
