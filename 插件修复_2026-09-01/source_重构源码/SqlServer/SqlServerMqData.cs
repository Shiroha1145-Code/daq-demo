using System;
using System.ComponentModel;
using Snet.Model.attribute;
using Snet.Model.data;

namespace Snet.SqlServer;

public class SqlServerMqData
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
		public int Port { get; set; } = 1433;

		[Category("连接参数")]
		[Description("用户名")]
		[Display(true, true, true, ParamModel.dataCate.text)]
		public string UserId { get; set; } = "sa";

		[Category("连接参数")]
		[Description("密码")]
		[Display(true, true, true, ParamModel.dataCate.text)]
		public string Password { get; set; } = "";

		[Category("连接参数")]
		[Description("使用 Windows 集成身份验证（Integrated Security）")]
		[Display(true, true, true, ParamModel.dataCate.radio)]
		public bool IntegratedSecurity { get; set; }

		[Category("连接参数")]
		[Description("数据库名")]
		[Display(true, true, true, ParamModel.dataCate.text)]
		public string Database { get; set; } = "tomato";

		[Category("连接参数")]
		[Description("连接超时（秒）")]
		[Display(true, true, true, ParamModel.dataCate.unmber)]
		public int ConnectionTimeout { get; set; } = 10;

		[Category("连接参数")]
		[Description("是否启用 SSL 加密（Encrypt）")]
		[Display(true, true, true, ParamModel.dataCate.radio)]
		public bool Encrypt { get; set; }

		[Category("连接参数")]
		[Description("信任服务器证书（TrustServerCertificate，自签名证书需开启）")]
		[Display(true, true, true, ParamModel.dataCate.radio)]
		public bool TrustServerCertificate { get; set; } = true;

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
