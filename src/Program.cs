using OpenAI;
using OpenAI.Chat;
using System.ClientModel;
using System.Diagnostics;
using System.Text.Json.Nodes;

if (args.Length < 2 || args[0] != "-p") {
	throw new Exception("Usage: program -p <prompt>");
}

var prompt = args[1];

if (string.IsNullOrEmpty(prompt)) {
	throw new Exception("Prompt must not be empty");
}

var apiKey = Environment.GetEnvironmentVariable("OPENROUTER_API_KEY");
var baseUrl = Environment.GetEnvironmentVariable("OPENROUTER_BASE_URL") ?? "https://openrouter.ai/api/v1";

if (string.IsNullOrEmpty(apiKey)) {
	throw new Exception("OPENROUTER_API_KEY is not set");
}

var client = new ChatClient(
	model: "anthropic/claude-haiku-4.5",
	credential: new ApiKeyCredential(apiKey),
	options: new OpenAIClientOptions { Endpoint = new Uri(baseUrl) }
);

var readTool = ChatTool.CreateFunctionTool(
	functionName: "Read",
	functionDescription: "Read and return the contents of a file",
	functionParameters: BinaryData.FromBytes("""
        {
            "type":"object",
            "properties":{
                "file_path":{
                    "type":"string",
                    "description":"The path to the file to read"
                    }
            },
            "required":["file_path"]
        }
        """u8.ToArray())
	);

var writeTool = ChatTool.CreateFunctionTool(
		functionName: "Write",
		functionDescription: "Write content to a file",
		functionParameters: BinaryData.FromBytes("""
			{
				"type":"object",
				"properties":{
					"file_path":{
						"type":"string",
						"description":"The path of the file to write to"
					},
					"content":{
						"type":"string",
						"description":"The content to write to the file"
					}
				},
				"required":["file_path", "content"]
			}
			"""u8.ToArray())
		);

var bashTool = ChatTool.CreateFunctionTool(
		functionName: "Bash",
		functionDescription: "Execute a shell command",
		functionParameters: BinaryData.FromBytes("""
			{
				"type":"object",
				"properties":{
					"command":{
						"type":"string",
						"description":"The command to execute"
					}
				},
				"required":["command"]
			}
			"""u8.ToArray())
	);

var options = new ChatCompletionOptions() { Tools = { readTool, writeTool, bashTool } };
List<ChatMessage> messages = new() { new UserChatMessage(prompt) };

ChatCompletion response = client.CompleteChat(
	messages,
	options: options
);


while (response.ToolCalls != null && response.ToolCalls.Count > 0) {
	messages.Add(new AssistantChatMessage(response));
	foreach (var call in response.ToolCalls) {

		string toolResponse = _ExecuteTool(call);
		ToolChatMessage toolMessage = ChatMessage.CreateToolMessage(toolCallId: call.Id, content: toolResponse);
		messages.Add(toolMessage);
	}

	response = client.CompleteChat(messages, options);
}

if (response.Content == null || response.Content.Count == 0) {
	throw new Exception("No choices in response");
}
else if (response.Content.Count == 1) {
	Console.WriteLine(response.Content[0].Text);
}

string _ReadTool(BinaryData? functionArguments)
{
	if (functionArguments != null) {
		var obj = JsonNode.Parse(functionArguments).AsObject();
		string filePath = obj["file_path"].ToString();
		string fileContent = File.ReadAllText(filePath);
		return fileContent;
	}
	return string.Empty;
}

string _ExecuteTool(ChatToolCall call)
{
	string toolResponse = string.Empty;
	switch (call.FunctionName) {
		case "Read":
			toolResponse = _ReadTool(call.FunctionArguments);
			break;
		case "Write":
			toolResponse = _WriteTool(call.FunctionArguments);
			break;
		case "Bash":
			toolResponse = _BashTool(call.FunctionArguments);
			break;
	}

	return toolResponse;
}

string _BashTool(BinaryData functionArguments)
{
	if (functionArguments != null) {
		var obj = JsonNode.Parse(functionArguments).AsObject();
		string command = obj["command"].ToString();
		
		using (Process process = new()) {
			process.StartInfo.WorkingDirectory = @"C:\Windows\System32";
			process.StartInfo.FileName = "cmd.exe";
			process.StartInfo.Arguments = $"/C {command}";
			process.StartInfo.UseShellExecute = false;
			process.StartInfo.CreateNoWindow = true;
			process.StartInfo.RedirectStandardOutput = true;
			process.StartInfo.RedirectStandardError = true;
			process.Start();

			// Synchronously read the standard output of the spawned process.
			StreamReader reader = process.StandardOutput;
			string output = reader.ReadToEnd();

			StreamReader errorReader = process.StandardError;
			string error = errorReader.ReadToEnd();

			process.WaitForExit();
			return string.IsNullOrEmpty(error) ? output : error;
		}
	}

	return string.Empty;
}

string _WriteTool(BinaryData functionArguments)
{
	if (functionArguments != null) {
		var obj = JsonNode.Parse(functionArguments).AsObject();
		string filePath = obj["file_path"].ToString();
		string content = obj["content"].ToString();
		File.WriteAllText(filePath, content);
	}
	return string.Empty;
}