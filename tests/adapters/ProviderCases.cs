using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Orderly.Runtime;

internal static class ProviderCases
{
    public static void Run()
    {
        var tools = Catalog();

        CheckDescribe(tools);
        CheckFunctionCalls(tools);
        CheckTextCalls(tools);
        CheckReplies(tools);
        CheckRejectedCalls(tools);
        CheckRejectedInputs(tools);

        Console.WriteLine("PASS ProviderCases: function/text 声明、调用、回填与严格拒绝");
    }

    static ModelTool[] Catalog() =>
    [
        new("lookup_item", "查找虚构条目。", Raw("""
            {"type":"object","properties":{"name":{"type":"string"},"options":{"type":"object"}},"required":["name"],"additionalProperties":false}
            """)),
        new("record_note", "记录一条虚构备注。", Raw("""
            {"type":"object","properties":{"text":{"type":"string"}},"required":["text"]}
            """))
    ];

    static void CheckDescribe(ModelTool[] tools)
    {
        var functions = ProviderAdapters.Describe("function", tools);
        Check(functions.ValueKind == JsonValueKind.Array && functions.GetArrayLength() == 2,
            "function 声明应为两项函数数组");
        for (var index = 0; index < tools.Length; index++)
        {
            var declaration = functions[index];
            Check(HasFields(declaration, "type", "function"), "函数声明只能包含 type 和 function");
            Check(declaration.GetProperty("type").GetString() == "function", "函数声明的 type");
            var function = declaration.GetProperty("function");
            Check(HasFields(function, "name", "description", "parameters"), "function 声明字段");
            Check(function.GetProperty("name").GetString() == tools[index].Alias, "函数名使用稳定别名");
            Check(function.GetProperty("description").GetString() == tools[index].Description, "函数说明原样声明");
            Check(Same(function.GetProperty("parameters"), tools[index].Schema), "函数参数 Schema 原样声明");
        }

        var texts = ProviderAdapters.Describe("text", tools);
        Check(texts.ValueKind == JsonValueKind.Array && texts.GetArrayLength() == 2,
            "text 声明应为工具数组");
        for (var index = 0; index < tools.Length; index++)
        {
            var declaration = texts[index];
            Check(HasFields(declaration, "name", "description", "parameters"), "text 工具声明字段");
            Check(declaration.GetProperty("name").GetString() == tools[index].Alias, "text 声明使用稳定别名");
            Check(declaration.GetProperty("description").GetString() == tools[index].Description, "text 说明原样声明");
            Check(Same(declaration.GetProperty("parameters"), tools[index].Schema), "text 参数 Schema 原样声明");
        }

        var none = Array.Empty<ModelTool>();
        foreach (var format in new[] { "function", "text" })
        {
            var empty = ProviderAdapters.Describe(format, none);
            Check(empty.ValueKind == JsonValueKind.Array && empty.GetArrayLength() == 0,
                format + " 空目录应声明为空数组");
        }
    }

    static void CheckFunctionCalls(ModelTool[] tools)
    {
        var request = Raw("""
            {
              "id": "call/001-Δ",
              "type": "function",
              "function": {
                "name": "lookup_item",
                "arguments": " {\"name\":\"widget\",\"options\":{\"limit\":2,\"flags\":[true,null,\"x\"]},\"unmodelled\":{\"any\":\"value\"}} "
              }
            }
            """);
        var call = ProviderAdapters.Parse("function", request, tools);
        Check(call.Id == "call/001-Δ", "function 调用 ID 原样保留");
        Check(call.Alias == "lookup_item", "function 调用解析别名");
        Check(call.Arguments.ValueKind == JsonValueKind.Object, "function 参数字符串解析为对象");
        Check(Same(call.Arguments, Raw("""
            {"name":"widget","options":{"limit":2,"flags":[true,null,"x"]},"unmodelled":{"any":"value"}}
            """)), "function 参数值完整保留");

        var empty = ProviderAdapters.Parse("function", Raw("""
            {"id":"call-empty","type":"function","function":{"name":"record_note","arguments":"{}"}}
            """), tools);
        Check(empty.Arguments.ValueKind == JsonValueKind.Object && !empty.Arguments.EnumerateObject().Any(),
            "function 接受空对象参数");

        var unvalidated = ProviderAdapters.Parse("function", Raw("""
            {"id":"call-no-schema-check","type":"function","function":{"name":"record_note","arguments":"{\"unknown\":[\"anything\"],\"count\":1}"}}
            """), tools);
        Check(unvalidated.Alias == "record_note" &&
              unvalidated.Arguments.GetProperty("unknown")[0].GetString() == "anything",
            "适配器不代替宿主校验参数内部 Schema");

        ModelCall afterDispose;
        using (var document = JsonDocument.Parse("""
            {"id":"call-doc","type":"function","function":{"name":"lookup_item","arguments":"{\"name\":\"temporary\"}"}}
            """))
        {
            afterDispose = ProviderAdapters.Parse("function", document.RootElement, tools);
        }
        Check(afterDispose.Arguments.GetProperty("name").GetString() == "temporary",
            "function 返回的参数不依赖来源 JsonDocument 的生命周期");
    }

    static void CheckTextCalls(ModelTool[] tools)
    {
        var objectRequest = Raw("""
            {"id":"text-01","name":"lookup_item","arguments":{"query":"widget","filters":{"active":true},"count":3,"tags":["a",null]}}
            """);
        var fromObject = ProviderAdapters.Parse("text", objectRequest, tools);
        Check(fromObject.Id == "text-01" && fromObject.Alias == "lookup_item", "text 对象调用标识");
        Check(Same(fromObject.Arguments, Raw("""
            {"query":"widget","filters":{"active":true},"count":3,"tags":["a",null]}
            """)), "text 对象参数原样保留");

        var encoded = """
            {
              "id": "文本/02",
              "name": "record_note",
              "arguments": {"text":"虚构备注","nested":{"ok":true},"list":[1,2,3]}
            }
            """;
        var fromString = ProviderAdapters.Parse("text", JsonText(encoded), tools);
        Check(fromString.Id == "文本/02" && fromString.Alias == "record_note", "text 纯 JSON 字符串调用标识");
        Check(Same(fromString.Arguments, Raw("""
            {"text":"虚构备注","nested":{"ok":true},"list":[1,2,3]}
            """)), "text 纯 JSON 字符串参数原样保留");

        var empty = ProviderAdapters.Parse("text", JsonText("""{"id":"text-empty","name":"lookup_item","arguments":{}}"""), tools);
        Check(empty.Arguments.ValueKind == JsonValueKind.Object && !empty.Arguments.EnumerateObject().Any(),
            "text 接受空对象参数");

        var unvalidated = ProviderAdapters.Parse("text", Raw("""
            {"id":"text-no-schema-check","name":"record_note","arguments":{"unknown":true,"count":1}}
            """), tools);
        Check(unvalidated.Alias == "record_note" && unvalidated.Arguments.GetProperty("unknown").GetBoolean(),
            "text 适配器不代替宿主校验参数内部 Schema");

        ModelCall afterDispose;
        using (var document = JsonDocument.Parse("""
            {"id":"text-doc","name":"lookup_item","arguments":{"name":"temporary"}}
            """))
        {
            afterDispose = ProviderAdapters.Parse("text", document.RootElement, tools);
        }
        Check(afterDispose.Arguments.GetProperty("name").GetString() == "temporary",
            "text 返回的参数不依赖来源 JsonDocument 的生命周期");
    }

    static void CheckReplies(ModelTool[] tools)
    {
        var call = ProviderAdapters.Parse("function", Raw("""
            {"id":"call/result-Δ","type":"function","function":{"name":"lookup_item","arguments":"{\"name\":\"widget\"}"}}
            """), tools);
        var result = Raw("""
            {"items":[{"id":7,"label":"虚构"}],"ok":true,"note":null}
            """);

        var success = ProviderAdapters.Reply("function", call, result, false);
        Check(HasFields(success, "role", "tool_call_id", "content"), "function 回填只含标准工具消息字段");
        Check(success.GetProperty("role").GetString() == "tool", "function 回填 role=tool");
        Check(success.GetProperty("tool_call_id").GetString() == call.Id, "function 回填原调用 ID");
        var content = success.GetProperty("content");
        Check(content.ValueKind == JsonValueKind.String, "function 回填 content 为 JSON 字符串");
        var payload = Raw(content.GetString()!);
        Check(HasFields(payload, "result", "isError"), "function content 载荷字段");
        Check(!payload.GetProperty("isError").GetBoolean(), "function 成功回填 isError=false");
        Check(Same(payload.GetProperty("result"), result), "function 成功回填保留结果");

        var failureResult = Raw("""
            {"code":"DENIED","message":"虚构失败"}
            """);
        var failure = ProviderAdapters.Reply("function", call, failureResult, true);
        Check(HasFields(failure, "role", "tool_call_id", "content") &&
              failure.GetProperty("role").GetString() == "tool" &&
              failure.GetProperty("tool_call_id").GetString() == call.Id,
            "function 失败回填保持工具消息与原调用 ID");
        var failurePayload = Raw(failure.GetProperty("content").GetString()!);
        Check(failurePayload.GetProperty("isError").GetBoolean(), "function 失败回填 isError=true");
        Check(Same(failurePayload.GetProperty("result"), failureResult), "function 失败回填保留错误结果");

        var textCall = ProviderAdapters.Parse("text", Raw("""
            {"id":"文本/result-Δ","name":"lookup_item","arguments":{"name":"widget"}}
            """), tools);
        var textSuccess = ProviderAdapters.Reply("text", textCall, result, false);
        Check(HasFields(textSuccess, "id", "name", "result", "isError"), "text 回填字段");
        Check(textSuccess.GetProperty("id").GetString() == textCall.Id, "text 回填原调用 ID");
        Check(textSuccess.GetProperty("name").GetString() == textCall.Alias, "text 回填原调用别名");
        Check(!textSuccess.GetProperty("isError").GetBoolean(), "text 成功回填 isError=false");
        Check(Same(textSuccess.GetProperty("result"), result), "text 成功回填保留结果");

        var textFailure = ProviderAdapters.Reply("text", textCall, JsonSerializer.SerializeToElement("虚构失败"), true);
        Check(textFailure.GetProperty("isError").GetBoolean(), "text 失败回填 isError=true");
        Check(textFailure.GetProperty("result").GetString() == "虚构失败", "text 失败回填保留标量结果");
        Check(textFailure.GetProperty("id").GetString() == textCall.Id &&
              textFailure.GetProperty("name").GetString() == textCall.Alias,
            "text 失败回填保持调用关联");

        JsonElement persisted;
        using (var document = JsonDocument.Parse("""{"value":"kept"}"""))
        {
            persisted = ProviderAdapters.Reply("function", call, document.RootElement, false);
        }
        Check(Raw(persisted.GetProperty("content").GetString()!)
                .GetProperty("result").GetProperty("value").GetString() == "kept",
            "function 回填结果不依赖来源 JsonDocument 的生命周期");
    }

    static void CheckRejectedCalls(ModelTool[] tools)
    {
        RejectFunction(tools, """
            {"id":"call-extra","type":"function","function":{"name":"lookup_item","arguments":"{}"},"extra":true}
            """, "function 未知顶层字段");
        RejectFunction(tools, """
            {"id":"call-confirm","type":"function","function":{"name":"lookup_item","arguments":"{}"},"confirmed":true}
            """, "function 额外确认字段");
        RejectFunction(tools, """
            {"id":"call-auth","type":"function","function":{"name":"lookup_item","arguments":"{}"},"authorized":true}
            """, "function 额外授权字段");
        RejectFunction(tools, """
            {"id":"call-function-extra","type":"function","function":{"name":"lookup_item","arguments":"{}","confirmed":true}}
            """, "function 内嵌额外确认字段");
        RejectFunction(tools, """
            {"id":"call-function-unknown","type":"function","function":{"name":"lookup_item","arguments":"{}","extra":true}}
            """, "function 内嵌未知字段");
        RejectFunction(tools, """
            {"id":"call-dup-id","id":"call-other","type":"function","function":{"name":"lookup_item","arguments":"{}"}}
            """, "function 重复顶层属性");
        RejectFunction(tools, """
            {"id":"call-dup-name","type":"function","function":{"name":"lookup_item","name":"record_note","arguments":"{}"}}
            """, "function 重复函数属性");
        RejectFunction(tools, """
            {"id":"call-dup-args","type":"function","function":{"name":"lookup_item","arguments":"{\"name\":\"widget\",\"name\":\"gadget\"}"}}
            """, "function 参数字符串重复属性");
        RejectFunction(tools, """
            {"id":"call-dup-nested","type":"function","function":{"name":"lookup_item","arguments":"{\"outer\":{\"k\":1,\"k\":2}}"}}
            """, "function 深层重复属性");
        RejectFunction(tools, """
            {"id":"call-dup-escaped","type":"function","function":{"name":"lookup_item","arguments":"{\"a\":1,\"\\u0061\":2}"}}
            """, "function 转义后同名的重复属性");
        RejectFunction(tools, """
            {"id":"call-dup-array","type":"function","function":{"name":"lookup_item","arguments":"{\"items\":[{\"k\":1,\"k\":2}]}"}}
            """, "function 数组内对象重复属性");
        RejectFunction(tools, """
            {"id":"","type":"function","function":{"name":"lookup_item","arguments":"{}"}}
            """, "function 空 ID");
        RejectFunction(tools, """
            {"id":" \t\n ","type":"function","function":{"name":"lookup_item","arguments":"{}"}}
            """, "function 空白 ID");
        RejectFunction(tools, """
            {"id":7,"type":"function","function":{"name":"lookup_item","arguments":"{}"}}
            """, "function 非字符串 ID");
        RejectFunction(tools, """
            {"type":"function","function":{"name":"lookup_item","arguments":"{}"}}
            """, "function 缺少 ID");
        RejectFunction(tools, """
            {"id":"call-type","type":"text","function":{"name":"lookup_item","arguments":"{}"}}
            """, "function 的 type 错误");
        RejectFunction(tools, """
            {"id":"call-type","type":"Function","function":{"name":"lookup_item","arguments":"{}"}}
            """, "function 的 type 大小写错误");
        RejectFunction(tools, """
            {"id":"call-type","type":1,"function":{"name":"lookup_item","arguments":"{}"}}
            """, "function 的 type 非字符串");
        RejectFunction(tools, """
            {"id":"call-no-type","function":{"name":"lookup_item","arguments":"{}"}}
            """, "function 缺少 type");
        RejectFunction(tools, """
            {"id":"call-no-function","type":"function"}
            """, "function 缺少 function");
        RejectFunction(tools, """
            {"id":"call-function-array","type":"function","function":[]}
            """, "function 字段为数组");
        RejectFunction(tools, """
            {"id":"call-function-string","type":"function","function":"lookup_item"}
            """, "function 字段为字符串");
        RejectFunction(tools, """
            {"id":"call-function-null","type":"function","function":null}
            """, "function 字段为 null");
        RejectFunction(tools, """
            {"id":"call-no-name","type":"function","function":{"arguments":"{}"}}
            """, "function 缺少 name");
        RejectFunction(tools, """
            {"id":"call-no-args","type":"function","function":{"name":"lookup_item"}}
            """, "function 缺少 arguments");
        RejectFunction(tools, """
            {"id":"call-alias","type":"function","function":{"name":"missing_tool","arguments":"{}"}}
            """, "function 未知别名");
        RejectFunction(tools, """
            {"id":"call-alias-case","type":"function","function":{"name":"LOOKUP_ITEM","arguments":"{}"}}
            """, "function 别名区分大小写");
        RejectFunction(tools, """
            {"id":"call-alias-space","type":"function","function":{"name":" lookup_item","arguments":"{}"}}
            """, "function 别名不做修剪");
        RejectFunction(tools, """
            {"id":"call-alias-empty","type":"function","function":{"name":"","arguments":"{}"}}
            """, "function 空别名");
        RejectFunction(tools, """
            {"id":"call-alias-type","type":"function","function":{"name":7,"arguments":"{}"}}
            """, "function 别名非字符串");
        RejectFunction(tools, """
            {"id":"call-args-null","type":"function","function":{"name":"lookup_item","arguments":null}}
            """, "function 参数字符串为 null");
        RejectFunction(tools, """
            {"id":"call-args-object","type":"function","function":{"name":"lookup_item","arguments":{}}}
            """, "function 参数直接给对象");
        RejectFunction(tools, """
            {"id":"call-args-array","type":"function","function":{"name":"lookup_item","arguments":[]}}
            """, "function 参数直接给数组");
        RejectFunction(tools, """
            {"id":"call-args-number","type":"function","function":{"name":"lookup_item","arguments":1}}
            """, "function 参数直接给数字");
        RejectFunction(tools, """
            {"id":"call-args-empty","type":"function","function":{"name":"lookup_item","arguments":""}}
            """, "function 参数字符串为空");
        RejectFunction(tools, """
            {"id":"call-args-blank","type":"function","function":{"name":"lookup_item","arguments":" \t "}}
            """, "function 参数字符串为空白");
        RejectFunction(tools, """
            {"id":"call-args-broken","type":"function","function":{"name":"lookup_item","arguments":"{"}}
            """, "function 参数不是完整 JSON");
        RejectFunction(tools, """
            {"id":"call-args-list","type":"function","function":{"name":"lookup_item","arguments":"[]"}}
            """, "function 参数是 JSON 数组");
        RejectFunction(tools, """
            {"id":"call-args-nulljson","type":"function","function":{"name":"lookup_item","arguments":"null"}}
            """, "function 参数是 JSON null");
        RejectFunction(tools, """
            {"id":"call-args-numberjson","type":"function","function":{"name":"lookup_item","arguments":"42"}}
            """, "function 参数是 JSON 数字");
        RejectFunction(tools, """
            {"id":"call-args-booljson","type":"function","function":{"name":"lookup_item","arguments":"true"}}
            """, "function 参数是 JSON 布尔");
        RejectFunction(tools, """
            {"id":"call-args-stringjson","type":"function","function":{"name":"lookup_item","arguments":"\"hello\""}}
            """, "function 参数是 JSON 字符串");
        RejectFunction(tools, """
            {"id":"call-args-trailing","type":"function","function":{"name":"lookup_item","arguments":"{} trailing"}}
            """, "function 参数含尾随文本");
        RejectFunction(tools, """
            {"id":"call-args-two","type":"function","function":{"name":"lookup_item","arguments":"{} {}"}}
            """, "function 参数含两个 JSON 值");
        RejectFunction(tools, """
            {"id":"call-args-comma","type":"function","function":{"name":"lookup_item","arguments":"{\"x\":1,}"}}
            """, "function 参数含尾随逗号");
        RejectFunction(tools, """
            {"id":"call-args-comment","type":"function","function":{"name":"lookup_item","arguments":"{\"x\":1} // note"}}
            """, "function 参数含注释");
        RejectFunction(tools, """
            {"id":"call-args-fence","type":"function","function":{"name":"lookup_item","arguments":"```json\n{}\n```"}}
            """, "function 参数含 Markdown 围栏");

        var validFunction = """
            {"id":"call-encoded","type":"function","function":{"name":"lookup_item","arguments":"{}"}}
            """;
        Reject(() => ProviderAdapters.Parse("function", Raw("[" + validFunction + "]"), tools),
            "function 拒绝批量调用数组");
        Reject(() => ProviderAdapters.Parse("function", JsonText(validFunction), tools),
            "function 不接受字符串包装的调用");
        Reject(() => ProviderAdapters.Parse("function", JsonText("请调用 lookup_item"), tools),
            "function 拒绝普通聊天文本");
        Reject(() => ProviderAdapters.Parse("function", JsonText("普通聊天"), tools),
            "function 拒绝中文普通聊天");
        Reject(() => ProviderAdapters.Parse("function", Raw("null"), tools),
            "function 拒绝 JSON null");
        Reject(() => ProviderAdapters.Parse("function", JsonSerializer.SerializeToElement(1), tools),
            "function 拒绝数字请求");
        Reject(() => ProviderAdapters.Parse("function", JsonSerializer.SerializeToElement(false), tools),
            "function 拒绝布尔请求");
        Reject(() => ProviderAdapters.Parse("function", default, tools),
            "function 拒绝 Undefined 请求");

        const string validText = """{"id":"text-1","name":"lookup_item","arguments":{"query":"widget"}}""";
        RejectText(tools, """
            {"id":"text-1","name":"lookup_item","arguments":{"query":"widget"},"extra":true}
            """, "text 未知顶层字段");
        RejectText(tools, """
            {"id":"text-1","name":"lookup_item","arguments":{"query":"widget"},"confirmed":true}
            """, "text 额外确认字段");
        RejectText(tools, """
            {"id":"text-1","name":"lookup_item","arguments":{"query":"widget"},"authorized":true}
            """, "text 额外授权字段");
        RejectText(tools, """
            {"id":"text-1","name":"lookup_item","arguments":{"query":"widget"},"approval":{"granted":true}}
            """, "text 额外批准字段");
        RejectText(tools, """
            {"id":"text-1","name":"lookup_item","arguments":{"query":"widget"},"type":"function"}
            """, "text 混入 function 字段");
        RejectText(tools, """
            {"id":"text-1","id":"text-2","name":"lookup_item","arguments":{"query":"widget"}}
            """, "text 重复 ID 属性");
        RejectText(tools, """
            {"id":"text-1","name":"lookup_item","name":"record_note","arguments":{"query":"widget"}}
            """, "text 重复 name 属性");
        RejectText(tools, """
            {"id":"text-1","name":"lookup_item","arguments":{"query":"widget"},"arguments":{"query":"other"}}
            """, "text 重复 arguments 属性");
        RejectText(tools, """
            {"id":"text-1","name":"lookup_item","arguments":{"query":"widget","query":"gadget"}}
            """, "text arguments 内重复属性");
        RejectText(tools, """
            {"id":"text-1","name":"lookup_item","arguments":{"nested":{"k":1,"k":2}}}
            """, "text arguments 深层重复属性");
        RejectText(tools, """
            {"id":"text-1","name":"lookup_item","arguments":{"items":[{"k":1,"\u006b":2}]}}
            """, "text arguments 数组内转义重复属性");
        RejectText(tools, """
            {"id":"","name":"lookup_item","arguments":{}}
            """, "text 空 ID");
        RejectText(tools, """
            {"id":" \t\n ","name":"lookup_item","arguments":{}}
            """, "text 空白 ID");
        RejectText(tools, """
            {"id":7,"name":"lookup_item","arguments":{}}
            """, "text 非字符串 ID");
        RejectText(tools, """
            {"name":"lookup_item","arguments":{}}
            """, "text 缺少 ID");
        RejectText(tools, """
            {"id":"text-1","arguments":{}}
            """, "text 缺少 name");
        RejectText(tools, """
            {"id":"text-1","name":"lookup_item"}
            """, "text 缺少 arguments");
        RejectText(tools, """
            {"id":"text-1","name":"missing_tool","arguments":{}}
            """, "text 未知别名");
        RejectText(tools, """
            {"id":"text-1","name":"LOOKUP_ITEM","arguments":{}}
            """, "text 别名区分大小写");
        RejectText(tools, """
            {"id":"text-1","name":"lookup_item ","arguments":{}}
            """, "text 别名不做修剪");
        RejectText(tools, """
            {"id":"text-1","name":"","arguments":{}}
            """, "text 空别名");
        RejectText(tools, """
            {"id":"text-1","name":7,"arguments":{}}
            """, "text 别名非字符串");
        RejectText(tools, """
            {"id":"text-1","name":"lookup_item","arguments":[]}
            """, "text 参数为数组");
        RejectText(tools, """
            {"id":"text-1","name":"lookup_item","arguments":"{}"}
            """, "text 参数为字符串");
        RejectText(tools, """
            {"id":"text-1","name":"lookup_item","arguments":42}
            """, "text 参数为数字");
        RejectText(tools, """
            {"id":"text-1","name":"lookup_item","arguments":true}
            """, "text 参数为布尔");
        RejectText(tools, """
            {"id":"text-1","name":"lookup_item","arguments":null}
            """, "text 参数为 null");

        string[] invalidStrings =
        [
            "",
            " \n\t ",
            "你好，请帮我查看一下。",
            "lookup_item",
            "\"lookup_item\"",
            "请调用 " + validText,
            validText + " 谢谢",
            "```json\n" + validText + "\n```",
            validText + validText,
            "[" + validText + "]",
            "null",
            "42",
            "true",
            "{\"id\":\"text-1\",\"name\":\"lookup_item\",\"arguments\":{},}",
            "{\"id\":\"text-1\",\"name\":\"lookup_item\",\"arguments\":{}} // note",
            "// note\n" + validText,
            "{\"id\":\"text-1\",\"name\":\"lookup_item\",\"arguments\":[]}",
            "{\"id\":\"text-1\",\"type\":\"function\",\"function\":{\"name\":\"lookup_item\",\"arguments\":\"{}\"}}",
            "{\"id\":\"text-1\",\"id\":\"text-2\",\"name\":\"lookup_item\",\"arguments\":{}}"
        ];
        foreach (var candidate in invalidStrings)
            Reject(() => ProviderAdapters.Parse("text", JsonText(candidate), tools),
                "text 拒绝非单一合法对象字符串：" + candidate);

        Reject(() => ProviderAdapters.Parse("text", JsonText(JsonSerializer.Serialize(validText)), tools),
            "text 拒绝双重编码的调用字符串");
        RejectText(tools, "[" + validText + "]", "text 拒绝对象数组");
        RejectText(tools, "7", "text 拒绝数字对象");
        RejectText(tools, "true", "text 拒绝布尔对象");
        RejectText(tools, "null", "text 拒绝 null 对象");
        Reject(() => ProviderAdapters.Parse("text", default, tools), "text 拒绝 Undefined 请求");
    }

    static void CheckRejectedInputs(ModelTool[] tools)
    {
        var validFunction = Raw("""
            {"id":"call-format","type":"function","function":{"name":"lookup_item","arguments":"{}"}}
            """);
        var validText = Raw("""{"id":"text-format","name":"lookup_item","arguments":{}}""");
        string[] badFormats = ["", " ", "Text", "Function", "FUNCTION", "openai", "text ", " text", "json", "tool"];
        foreach (var format in badFormats)
        {
            Reject(() => ProviderAdapters.Describe(format, tools), "未知格式 Describe：" + format);
            Reject(() => ProviderAdapters.Parse(format, validFunction, tools), "未知格式 Parse function：" + format);
            Reject(() => ProviderAdapters.Parse(format, validText, tools), "未知格式 Parse text：" + format);
            Reject(() => ProviderAdapters.Reply(format, new ModelCall("id", "lookup_item", Raw("{}")), Raw("{}"), false),
                "未知格式 Reply：" + format);
        }
        Reject(() => ProviderAdapters.Describe(null!, tools), "格式为 null");
        Reject(() => ProviderAdapters.Parse(null!, validText, tools), "Parse 格式为 null");
        Reject(() => ProviderAdapters.Reply(null!, new ModelCall("id", "lookup_item", Raw("{}")), Raw("{}"), false),
            "Reply 格式为 null");

        Reject(() => ProviderAdapters.Describe("function", null!), "Describe tools 为 null");
        Reject(() => ProviderAdapters.Parse("function", validFunction, null!), "Parse tools 为 null");
        Reject(() => ProviderAdapters.Describe("text", null!), "Describe text tools 为 null");
        Reject(() => ProviderAdapters.Parse("text", validText, null!), "Parse text tools 为 null");

        foreach (var format in new[] { "function", "text" })
        {
            var duplicateAlias = new[] { tools[0], new ModelTool("lookup_item", "重复", Raw("{}")) };
            Reject(() => ProviderAdapters.Describe(format, duplicateAlias), format + " 拒绝重复别名声明");
            Reject(() => ProviderAdapters.Parse(format, format == "function" ? validFunction : validText, duplicateAlias),
                format + " 拒绝有歧义的重复别名目录");
            Reject(() => ProviderAdapters.Describe(format, [new ModelTool("", "空别名", Raw("{}"))]),
                format + " 拒绝空别名声明");
            Reject(() => ProviderAdapters.Describe(format, [new ModelTool("tool", null!, Raw("{}"))]),
                format + " 拒绝空说明声明");
            Reject(() => ProviderAdapters.Describe(format, [new ModelTool("tool", "说明", default)]),
                format + " 拒绝 Undefined Schema 声明");
            Reject(() => ProviderAdapters.Describe(format, [new ModelTool("tool", "说明", Raw("null"))]),
                format + " 拒绝 null Schema 声明");
            Reject(() => ProviderAdapters.Parse(format,
                    format == "function" ? validFunction : validText, Array.Empty<ModelTool>()),
                format + " 空目录拒绝调用");
        }

        var call = new ModelCall("call-reply", "lookup_item", Raw("{}"));
        Reject(() => ProviderAdapters.Reply("function", null!, Raw("{}"), false), "Reply 拒绝 null 调用");
        Reject(() => ProviderAdapters.Reply("text", null!, Raw("{}"), false), "Reply text 拒绝 null 调用");
        Reject(() => ProviderAdapters.Reply("function", call, default, false), "Reply 拒绝 Undefined 结果");
        Reject(() => ProviderAdapters.Reply("text", call, default, true), "Reply text 拒绝 Undefined 结果");
        Reject(() => ProviderAdapters.Reply("function",
                new ModelCall("", "lookup_item", Raw("{}")), Raw("{}"), false), "Reply 拒绝空调用 ID");
        Reject(() => ProviderAdapters.Reply("text",
                new ModelCall(" ", "lookup_item", Raw("{}")), Raw("{}"), false), "Reply text 拒绝空白调用 ID");
        Reject(() => ProviderAdapters.Reply("function",
                new ModelCall("id", "", Raw("{}")), Raw("{}"), false), "Reply 拒绝空别名");
        Reject(() => ProviderAdapters.Reply("text",
                new ModelCall("id", " ", Raw("{}")), Raw("{}"), false), "Reply text 拒绝空白别名");
    }

    static void RejectFunction(ModelTool[] tools, string request, string context) =>
        Reject(() => ProviderAdapters.Parse("function", Raw(request), tools), context);

    static void RejectText(ModelTool[] tools, string request, string context) =>
        Reject(() => ProviderAdapters.Parse("text", Raw(request), tools), context);

    static JsonElement Raw(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    static JsonElement JsonText(string text) => JsonSerializer.SerializeToElement(text);

    static bool Same(JsonElement left, JsonElement right) => JsonElement.DeepEquals(left, right);

    static bool HasFields(JsonElement value, params string[] fields) =>
        value.ValueKind == JsonValueKind.Object &&
        value.EnumerateObject().Select(property => property.Name).SequenceEqual(fields, StringComparer.Ordinal);

    static void Check(bool condition, string context)
    {
        if (!condition)
            throw new InvalidOperationException("ProviderCases 失败：" + context);
    }

    static void Reject(Action action, string context)
    {
        try
        {
            action();
        }
        catch (InvalidDataException)
        {
            return;
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException(
                "ProviderCases 失败：" + context + "（应抛出 InvalidDataException，实际为 " + exception.GetType().Name + "）",
                exception);
        }
        throw new InvalidOperationException("ProviderCases 失败：接受了无效输入（" + context + "）");
    }
}
