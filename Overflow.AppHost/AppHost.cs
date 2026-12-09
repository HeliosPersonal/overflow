var builder = DistributedApplication.CreateBuilder(args);

#pragma warning disable ASPIRECERTIFICATES001
var keycloak = builder
    .AddKeycloak("keycloak", 6001)
    .WithoutHttpsCertificate()
#pragma warning restore ASPIRECERTIFICATES001
    .WithDataVolume("keycloak-data")
    .WithEnvironment("KC_HTTP_ENABLED", "true")
    .WithEnvironment("KC_HOSTNAME_STRICT", "false")
    .WithEnvironment("KC_PROXY_HEADERS", "xforwarded")
    .WithEnvironment("VIRTUAL_HOST", "id.overflow.local")
    .WithEnvironment("VIRTUAL_PORT", "8080");

var postgres = builder
    .AddPostgres("postgres", port: 5432)
    .WithDataVolume("postgres-data")
    .WithPgWeb();

var profileDb = postgres.AddDatabase("profileDb");
var statDb = postgres.AddDatabase("statDb");
var estimationDb = postgres.AddDatabase("estimationDb");
var chatDb = postgres.AddDatabase("chatDb");
var modelsDb = postgres.AddDatabase("modelsDb");

var rabbitmq = builder.AddRabbitMQ("messaging")
    .WithDataVolume("rabbitmq-data")
    .WithManagementPlugin(port: 15672)
    .WithBindMount("./rabbitmq/enabled_plugins", "/etc/rabbitmq/enabled_plugins", isReadOnly: true);

#pragma warning disable ASPIRECERTIFICATES001
var redis = builder
    .AddRedis("redis")
    .WithRedisInsight()
    .WithoutHttpsCertificate()
#pragma warning restore ASPIRECERTIFICATES001
    .WithDataVolume("redis-data");

var ollama = builder.AddContainer("ollama", "ollama/ollama", "latest")
    .WithVolume("ollama-data", "/root/.ollama")
    .WithHttpEndpoint(port: 11434, targetPort: 11434, name: "ollama");

var ollamaReference = ollama.GetEndpoint("ollama");

var searxng = builder.AddContainer("searxng", "searxng/searxng", "latest")
    .WithBindMount("./searxng/settings.yml", "/etc/searxng/settings.yml", isReadOnly: true)
    .WithEnvironment("SEARXNG_SECRET", Guid.NewGuid().ToString("N"))
    .WithHttpEndpoint(port: 8080, targetPort: 8080, name: "searxng");

var searxngReference = searxng.GetEndpoint("searxng");

var profileService = builder.AddDotnetProject("profile-svc", "../Overflow.ProfileService")
    .WithReference(keycloak)
    .WithReference(profileDb)
    .WithReference(rabbitmq)
    .WaitFor(keycloak)
    .WaitFor(profileDb)
    .WaitFor(rabbitmq);

var statService = builder.AddDotnetProject("stat-svc", "../Overflow.StatsService")
    .WithReference(keycloak)
    .WithReference(statDb)
    .WithReference(rabbitmq)
    .WithReference(redis, "stat-redis")
    .WaitFor(keycloak)
    .WaitFor(statDb)
    .WaitFor(rabbitmq)
    .WaitFor(redis);

var estimationService = builder.AddDotnetProject("estimation-svc", "../Overflow.EstimationService")
    .WithReference(keycloak)
    .WithReference(estimationDb)
    .WithReference(redis, "estimation-redis")
    .WithReference(profileService)
    .WaitFor(keycloak)
    .WaitFor(estimationDb)
    .WaitFor(redis);

var notificationService = builder.AddDotnetProject("notification-svc", "../Overflow.NotificationService")
    .WithReference(keycloak)
    .WithReference(rabbitmq)
    .WaitFor(keycloak)
    .WaitFor(rabbitmq);

var chatService = builder.AddDotnetProject("chat-svc", "../Overflow.ChatService")
    .WithReference(keycloak)
    .WithReference(chatDb)
    .WithReference(modelsDb)
    .WithReference(rabbitmq)
    .WithReference(redis, "chat-redis")
    .WithEnvironment("ChatProviders__Ollama__Url", ollamaReference)
    .WithEnvironment("Search__Url", searxngReference)
    .WaitFor(keycloak)
    .WaitFor(chatDb)
    .WaitFor(modelsDb)
    .WaitFor(rabbitmq)
    .WaitFor(redis)
    .WaitFor(ollama)
    .WaitFor(searxng);

var yarp = builder
    .AddYarp("gateway")
    .WithHostPort(8001)
    .WithContainerRuntimeArgs("--add-host", "host.docker.internal:host-gateway")
    .WithConfiguration(yarpBuilder =>
    {
        yarpBuilder.AddRoute("/profiles/{**catch-all}", profileService);
        yarpBuilder.AddRoute("/stats/{**catch-all}", statService);
        yarpBuilder.AddRoute("/estimation/{**catch-all}", estimationService);
        yarpBuilder.AddRoute("/notifications/{**catch-all}", notificationService);
        yarpBuilder.AddRoute("/chats/{**catch-all}", chatService);
    });

var webapp = builder.AddJavaScriptApp("webapp", "../webapp", "dev")
    .WithReference(keycloak)
    .WithHttpEndpoint(env: "PORT", port: 3000, targetPort: 4000);

builder.Build().Run();
