using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using SpazaSure.Infrastructure.Data;
using SpazaSure.OrderService.Services;
using SpazaSure.Shared.Helpers;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.Configure<DeliveryPricingOptions>(
    builder.Configuration.GetSection("DeliveryPricing"));
builder.Services.AddScoped<DeliveryPricingService>();
builder.Services.AddHttpClient<OrderPaystackPaymentService>();
builder.Services.AddHttpClient<PaystackSplitPaymentService>(c => c.Timeout = TimeSpan.FromSeconds(30));
// Automatic supplier payouts (Paystack Transfers), when Paystack:AutomaticPayouts is true
builder.Services.AddHttpClient<PaystackTransferService>(c => c.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddHostedService<AutomaticPayoutWorker>();
builder.Services.AddHostedService<GroupBuyExpiryWorker>();
builder.Services.AddHostedService<SpazaSure.OrderService.Services.UnacceptedOrdersWorker>();

// RabbitMQ Event Publisher for notifications
builder.Services.AddSingleton(sp =>
{
    var config = sp.GetRequiredService<IConfiguration>();
    return new EventPublisher(
        host: config["RabbitMQ:Host"] ?? "localhost",
        username: config["RabbitMQ:Username"] ?? "spazasure",
        password: config["RabbitMQ:Password"] ?? "guest"
    );
});
// Admins get a notification when a request crashes
builder.Services.AddSingleton<SpazaSure.Shared.Helpers.IUnhandledErrorAlerts, SpazaSure.Infrastructure.Data.AdminErrorAlerts>();
// Phone alerts for drivers: new deliveries, ready to collect, cancelled
builder.Services.AddScoped<SpazaSure.Infrastructure.Data.DriverAlerts>();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "SpazaSure Order Service",
        Version = "v1",
        Description = "Manage supplier and spaza shop orders"
    });
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Enter your JWT token. Example: Bearer eyJhbGci..."
    });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
            },
            Array.Empty<string>()
        }
    });
});

builder.Services.AddDbContext<SpazaSureDbContext>(opt =>
    opt.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection"), o => o.MigrationsHistoryTable("__EFMigrationsHistory")).UseSnakeCaseNamingConvention());

var jwtSecret = SpazaSure.Shared.Helpers.JwtSecret.Require(builder.Configuration, builder.Environment.IsDevelopment());
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(opt =>
    {
        opt.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret)),
            ValidateIssuer = false,
            ValidateAudience = false,
            ClockSkew = TimeSpan.Zero
        };
    });

builder.Services.AddAuthorization();

builder.Services.AddCors(opt =>
    opt.AddPolicy("SupplierPortal", p =>
        p.SetIsOriginAllowed(SpazaSure.Shared.Helpers.CorsHelper.BuildOriginPredicate(builder.Configuration))
         .AllowAnyHeader()
         .AllowAnyMethod()
         .AllowCredentials()));

// Dashboard staff roles: which admin areas each staff member may view or manage.
builder.Services.AddScoped<SpazaSure.Shared.Helpers.IAdminAccessStore, SpazaSure.Infrastructure.Data.AdminAccessStore>();

var app = builder.Build();

app.UseSpazaSureExceptionHandling();
app.UseCors("SupplierPortal");
app.UseSwagger();
app.UseSwaggerUI(c =>
{
    c.SwaggerEndpoint("/swagger/v1/swagger.json", "SpazaSure Order Service v1");
    c.RoutePrefix = "swagger";
});

app.UseAuthentication();
app.UseAuthorization();
SpazaSure.Shared.Helpers.AdminAccessExtensions.UseAdminAccess(app);
app.MapControllers();
SpazaSure.Shared.Helpers.HealthEndpoint.MapHealth(app, "orders", (services, ct) =>
    Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
        .GetRequiredService<SpazaSure.Infrastructure.Data.SpazaSureDbContext>(services).Database.CanConnectAsync(ct));

app.Run();