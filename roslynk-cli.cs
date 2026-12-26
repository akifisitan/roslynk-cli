#:package ModelContextProtocol.Core@2.4.0
#:package System.CommandLine@2.0.15

using System.CommandLine;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

Console.InputEncoding = Encoding.UTF8;
Console.OutputEncoding = new UTF8Encoding(false);
using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cancellation.Cancel();
};

try
{
    var token = cancellation.Token;
    var transport = new HttpClientTransport(
        new HttpClientTransportOptions
        {
            Endpoint = GetEndpoint(),
            TransportMode = HttpTransportMode.StreamableHttp,
            Name = "Roslynk",
        }
    );
    await using var client = await McpClient.CreateAsync(transport, cancellationToken: token);
    var root = new RootCommand("Run tools on the local Roslynk daemon.");
    var instructions = new Option<bool>("--instructions")
    {
        Description = "Print the server workflow.",
    };
    root.Options.Add(instructions);
    root.SetAction(result =>
    {
        if (result.GetValue(instructions))
            Console.WriteLine(client.ServerInstructions);
        else
            Console.WriteLine("Run roslynk-cli --help to list tools.");
    });

    var tools = await client.ListToolsAsync(cancellationToken: token);
    foreach (var tool in tools.OrderBy(t => t.Name, StringComparer.Ordinal))
        root.Subcommands.Add(CreateCommand(client, tool));

    var parser = new ParserConfiguration { ResponseFileTokenReplacer = null };
    var invocation = new InvocationConfiguration { EnableDefaultExceptionHandler = false };
    var parsed = root.Parse(args.Length == 0 ? ["--help"] : args, parser);
    if (parsed.CommandResult.Command == root)
    {
        // The full server contracts belong in per-tool help.
        foreach (var command in root.Subcommands)
            command.Description = null;
    }
    return await parsed.InvokeAsync(invocation, token);
}
catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
{
    return 130;
}
catch (Exception error)
{
    Console.Error.WriteLine(error.Message);
    if (error.GetBaseException() is SocketException)
        Console.Error.WriteLine(
            "Check that Roslynk is running and ROSLYNK_URL matches its HTTP endpoint."
        );
    return 1;
}

static Uri GetEndpoint()
{
    var endpoint = Environment.GetEnvironmentVariable("ROSLYNK_URL") ?? "http://localhost:6502";
    if (
        !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
        || !uri.IsLoopback
        || uri.Scheme is not ("http" or "https")
    )
        throw new ArgumentException("ROSLYNK_URL must be a loopback HTTP or HTTPS URL.");
    return uri;
}

static Command CreateCommand(McpClient client, McpClientTool tool)
{
    var command = new Command(tool.Name, tool.Description);
    var input = new Option<string>("--input")
    {
        Description = "Read all arguments from a JSON file or - for stdin.",
    };
    command.Options.Add(input);

    var schema = tool.JsonSchema;
    var required = schema.TryGetProperty("required", out var names)
        ? names.EnumerateArray().Select(item => item.GetString()!).ToHashSet()
        : [];
    var options = new Dictionary<string, Option>();
    foreach (var property in schema.GetProperty("properties").EnumerateObject())
    {
        var option = CreateOption(property, required.Contains(property.Name));
        options.Add(property.Name, option);
        command.Options.Add(option);
    }

    command.SetAction(
        async (result, token) =>
        {
            var path = result.GetValue(input);
            var arguments = path is null ? [] : await ReadInput(path, token);
            foreach (var (name, option) in options)
            {
                // Omit implicit false values so the server applies its own defaults.
                if (result.GetResult(option) is not { Implicit: false } supplied)
                    continue;
                if (path is not null)
                    throw new ArgumentException(
                        "Use either --input or individual tool parameters."
                    );
                if (supplied.IdentifierTokenCount > 1)
                    throw new ArgumentException($"Duplicate parameter --{name}.");

                arguments[name] = option switch
                {
                    Option<bool> flag => JsonSerializer.SerializeToElement(
                        result.GetValue(flag),
                        CliJsonContext.Default.Boolean
                    ),
                    Option<int> number => JsonSerializer.SerializeToElement(
                        result.GetValue(number),
                        CliJsonContext.Default.Int32
                    ),
                    Option<string> text => JsonSerializer.SerializeToElement(
                        result.GetRequiredValue(text),
                        CliJsonContext.Default.String
                    ),
                    _ => supplied.GetValueOrDefault<JsonElement>(),
                };
            }

            foreach (var name in required)
                if (
                    !arguments.TryGetValue(name, out var value)
                    || value.ValueKind == JsonValueKind.Null
                )
                    throw new ArgumentException($"Missing required parameter --{name}.");

            return await Invoke(client, tool.Name, arguments, token);
        }
    );
    return command;
}

static Option CreateOption(JsonProperty property, bool required)
{
    var schema = property.Value;
    var type = schema.TryGetProperty("type", out var types)
        ? types.ValueKind switch
        {
            JsonValueKind.Array => types
                .EnumerateArray()
                .Select(t => t.GetString())
                .FirstOrDefault(t => t != "null"),
            _ => types.GetString(),
        }
        : null;

    var name = $"--{property.Name}";
    var option = type switch
    {
        "boolean" => (Option)new Option<bool>(name),
        "integer" => new Option<int>(name),
        "string" => new Option<string>(name),
        _ => new Option<JsonElement>(name)
        {
            CustomParser = result => JsonElement.Parse(result.Tokens.Single().Value),
        },
    };
    option.HelpName = type ?? "json";
    var description = schema.TryGetProperty("description", out var text) ? text.GetString() : "";
    if (schema.TryGetProperty("items", out var items))
        description += $" Item schema: {items.GetRawText()}";
    option.Description = required ? $"(required) {description}" : description;
    return option;
}

static async Task<int> Invoke(
    McpClient client,
    string name,
    Dictionary<string, JsonElement> arguments,
    CancellationToken token
)
{
    var response = await client.CallToolAsync(
        new CallToolRequestParams { Name = name, Arguments = arguments },
        token
    );

    var failed = response.IsError == true;
    foreach (var block in response.Content)
    {
        if (block is not TextContentBlock text)
            throw new InvalidOperationException($"Unexpected content type {block.Type}.");
        Console.Write(text.Text);
        failed |= text.Text.StartsWith("error=", StringComparison.Ordinal);
    }
    return failed ? 1 : 0;
}

static async Task<Dictionary<string, JsonElement>> ReadInput(string path, CancellationToken token)
{
    var json =
        path == "-"
            ? await Console.In.ReadToEndAsync(token)
            : await File.ReadAllTextAsync(path, token);
    var input = JsonElement.Parse(json);
    if (input.ValueKind != JsonValueKind.Object)
        throw new ArgumentException("Expected a JSON object containing tool arguments.");

    var arguments = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
    foreach (var field in input.EnumerateObject())
        if (!arguments.TryAdd(field.Name, field.Value))
            throw new ArgumentException($"Duplicate parameter --{field.Name}.");
    return arguments;
}

[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(int))]
internal partial class CliJsonContext : JsonSerializerContext;
