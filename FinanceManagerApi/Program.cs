using System.Text;
using FinanceManagerApi.Data;
using FinanceManagerApi.DbContext;
using FinanceManagerApi.Middlewares;
using FinanceManagerApi.Models.Entity.Identity;
using FinanceManagerApi.Options;
using FinanceManagerApi.Repository;
using FinanceManagerApi.Services;
using FinanceManagerApi.Services.Storage;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);
var connstring = builder.Configuration.GetConnectionString("CockroachDb");

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
	c.SwaggerDoc("v1", new OpenApiInfo { Title = "FinanceManager", Version = "v1" });

	c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
	{
		Description = "JWT Authorization header using the Bearer scheme. Example: \"Authorization: Bearer {token}\"",
		Name = "Authorization",
		In = ParameterLocation.Header,
		Type = SecuritySchemeType.ApiKey,
		Scheme = "Bearer"
	});

	c.AddSecurityRequirement(new OpenApiSecurityRequirement
	{
		{
			new OpenApiSecurityScheme
			{
				Reference = new OpenApiReference
				{
					Type = ReferenceType.SecurityScheme,
					Id = "Bearer"
				}
			},
			new string[] {}
		}
	});
});
builder.Services.AddAutoMapper(AppDomain.CurrentDomain.GetAssemblies());
builder.Services.AddDbContext<FinanceDbContext>(options =>
{
	options.UseNpgsql(connstring);
});

builder.Services.AddIdentity<UserProfile, IdentityRole>()
	.AddEntityFrameworkStores<FinanceDbContext>()
	.AddDefaultTokenProviders();

builder.Services.AddAuthentication(options =>
	{
		options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
		options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
		options.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
	})
	.AddJwtBearer(options =>
	{
		options.SaveToken = true;
		options.RequireHttpsMetadata = false;
		options.TokenValidationParameters = new TokenValidationParameters()
		{
			ValidateIssuerSigningKey = true,
			IssuerSigningKey = new SymmetricSecurityKey(Encoding.ASCII.GetBytes(builder.Configuration["JWT:Secret"])),
			ValidateIssuer = true,
			ValidIssuer = builder.Configuration["JWT:Issuer"],
			ValidateAudience = true,
			ValidAudience = builder.Configuration["JWT:Audience"],
		};
	});

builder.Services.AddAuthorizationBuilder();
builder.Services.AddHttpContextAccessor();
builder.Services.AddMemoryCache();
builder.Services.AddScoped<ICurrentUser, CurrentUser>();
builder.Services.AddScoped(typeof(IGenericRepository<>), typeof(GenericRepository<>));
builder.Services.AddScoped<IExpenseService, ExpenseService>();
builder.Services.AddScoped<IReceiptService, ReceiptService>();
builder.Services.AddScoped<ISettingsService, SettingsService>();
builder.Services.AddScoped<IBudgetService, BudgetService>();
builder.Services.AddScoped<ISavingsGoalService, SavingsGoalService>();
builder.Services.AddScoped<IFinancialAccountService, FinancialAccountService>();
builder.Services.AddScoped<IEventService, EventService>();

// Receipt softcopy storage (Backblaze B2 via its S3-compatible API). Singleton:
// the S3 client is thread-safe and is disposed with the app. Empty credentials
// leave the API running and only the receipt-photo endpoints answer 503.
builder.Services.Configure<B2Options>(builder.Configuration.GetSection("B2"));
builder.Services.AddSingleton<IReceiptStorage, B2ReceiptStorage>();
builder.Services.AddScoped<IReceiptImageService, ReceiptImageService>();
builder.Services.AddHttpClient<IGeminiReceiptScanService, GeminiReceiptScanService>(client =>
{
	client.BaseAddress = new Uri("https://generativelanguage.googleapis.com/");
	client.Timeout = TimeSpan.FromSeconds(90);
});
builder.Services.AddScoped<IIncomeService, IncomeService>();

builder.Services.Configure<IdentityOptions>(options =>
{
	options.Password.RequireDigit = false;
	options.Password.RequiredLength = 6;
	options.Password.RequireNonAlphanumeric = false;
	options.Password.RequireUppercase = false;
	options.Password.RequireLowercase = false;
	options.Password.RequiredUniqueChars = 0;
});

builder.Services.AddCors(options =>
{
	options.AddPolicy("AllowSites", builder =>
	{
		builder.AllowAnyOrigin()
			.AllowAnyMethod()
			.AllowAnyHeader();
	});
});

var app = builder.Build();
// Enable static files middleware

app.UseMiddleware<ExceptionMiddleware>();
app.UseStaticFiles();
if (app.Environment.IsDevelopment())
{
	app.UseSwagger();
	app.UseSwaggerUI();
}

app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.UseCors("AllowSites");

app.MapGet("/", async context =>
{
	context.Response.Redirect("/index.html");
});

// Liveness probe for the web app's status indicator (and for uptime checks).
// Deliberately dependency-free: it answers "is this process serving requests",
// so a CockroachDB outage still reports the API as reachable and the client can
// tell the two failures apart. Anonymous on purpose - no [Authorize] here.
app.MapGet("/health", () => Results.Ok(new
{
	status = "ok",
	time = DateTime.UtcNow
}));

if (app.Environment.IsDevelopment())
{
	using var scope = app.Services.CreateScope();
	await DbInitializer.SeedAsync(scope.ServiceProvider);
}

app.Run();
