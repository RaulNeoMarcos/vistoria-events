using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using StackExchange.Redis;

const string queue = "inspection.completed.v1";
var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;
var factory = new ConnectionFactory
{
    HostName = config["Broker"] ?? "localhost",
    UserName = config["BrokerUser"] ?? "guest",
    Password = config["BrokerPassword"] ?? "guest"
};
await using var connection = await factory.CreateConnectionAsync();
using var redis = await ConnectionMultiplexer.ConnectAsync(config["Cache"] ?? "localhost");
var db = redis.GetDatabase();
await using var channel = await connection.CreateChannelAsync(
    new CreateChannelOptions(true, true));
await channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false);

if (config["Role"] == "worker")
{
    await channel.BasicQosAsync(0, 8, false);
    var consumer = new AsyncEventingBasicConsumer(channel);
    consumer.ReceivedAsync += async (_, delivery) =>
    {
        if (!Guid.TryParseExact(System.Text.Encoding.UTF8.GetString(delivery.Body.Span), "D", out var id)
            || id == Guid.Empty)
        {
            await channel.BasicRejectAsync(delivery.DeliveryTag, false);
            return;
        }

        try
        {
            // One atomic write per inspection, even after a crash before ACK.
            var created = await db.StringSetAsync(Key(id), DateTimeOffset.UtcNow.ToString("O"),
                when: When.NotExists);
            Console.WriteLine($"{id:D} {(created ? "created" : "duplicate")}");
            await channel.BasicAckAsync(delivery.DeliveryTag, false);
        }
        catch (RedisException error)
        {
            Console.Error.WriteLine(error.Message);
            await Task.Delay(TimeSpan.FromSeconds(2));
            await channel.BasicNackAsync(delivery.DeliveryTag, false, true);
        }
    };
    await channel.BasicConsumeAsync(queue, false, consumer);
    await builder.Build().RunAsync();
    return;
}

var app = builder.Build();
// Serialize publishes on this channel. Scale the API with independent replicas.
using var gate = new SemaphoreSlim(1);
app.MapPost("/inspections/{id:guid}/complete", async Task<IResult> (Guid id, CancellationToken ct) =>
{
    if (id == Guid.Empty) return Results.BadRequest();
    await gate.WaitAsync(ct);
    try
    {
        await channel.BasicPublishAsync("", queue, true,
            new BasicProperties { Persistent = true, MessageId = id.ToString("D") },
            System.Text.Encoding.UTF8.GetBytes(id.ToString("D")), ct);
        return Results.Accepted($"/inspections/{id:D}", new { id });
    }
    finally { gate.Release(); }
});
app.MapGet("/inspections/{id:guid}", async Task<IResult> (Guid id) =>
{
    var completedAt = await db.StringGetAsync(Key(id));
    return completedAt.IsNull ? Results.NotFound()
        : Results.Ok(new { id, completedAt = completedAt.ToString() });
});
await app.RunAsync();

static string Key(Guid id) => $"inspection:{id:D}:completed";
