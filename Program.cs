var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddWindowsService(options => options.ServiceName = "Folder Cleaner Service");
builder.Services.AddHostedService<Worker>();

await builder.Build().RunAsync();
