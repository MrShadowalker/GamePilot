using GamePilot.Sdk;
return await StreamWorker.Run(t => new("日期", DateTime.Now.ToString("MM/dd ddd", System.Globalization.CultureInfo.GetCultureInfo("zh-CN"))));
