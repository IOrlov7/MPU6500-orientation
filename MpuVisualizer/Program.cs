using System.IO.Ports;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using System.Globalization;

var builder = WebApplication.CreateBuilder(args);

// Добавляем SignalR
builder.Services.AddSignalR();

// Разрешаем CORS для локальной разработки (если нужно)
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policy =>
    {
        policy.AllowAnyHeader().AllowAnyMethod().AllowAnyOrigin();
    });
});

var app = builder.Build();
app.UseCors("AllowAll");
app.UseDefaultFiles(); // Для отдачи index.html
app.UseStaticFiles();

// Маршрут для SignalR Hub
app.MapHub<MpuDataHub>("/mpuhub");

// Запуск фонового сервиса для чтения COM-порта
var serialPort = new SerialPort
{
    // ВНИМАНИЕ: Укажите ваш реальный COM-порт (например, "COM3" в Windows или "/dev/ttyUSB0" в Linux)
    PortName = "COM7", 
    BaudRate = 115200,
    ReadTimeout = 500
};

var hubContext = app.Services.GetRequiredService<IHubContext<MpuDataHub>>();

serialPort.DataReceived += (sender, e) =>
{
    try
    {
        string line = serialPort.ReadLine().Trim();
        
        // 1. Печатаем ВСЁ, что приходит из порта
        Console.WriteLine($"[RAW Serial]: {line}");

        if (line.StartsWith("DATA|"))
        {
            var data = ParseMpuData(line);
            if (data != null)
            {
                // 2. Печатаем успешный парсинг
                Console.WriteLine($"[OK Parsed] QW={data.QW}, QX={data.QX}, R={data.R}");
                hubContext.Clients.All.SendAsync("ReceiveMpuData", data);
            }
            else
            {
                // 3. Печатаем ошибку парсинга
                Console.WriteLine($"[PARSE ERROR] Не удалось распарсить строку: {line}");
            }
        }
        else if (line.StartsWith("ERROR|"))
        {
            Console.WriteLine($"[ESP32 Error]: {line}");
        }
    }
    catch (TimeoutException) { }
    catch (Exception ex)
    {
        Console.WriteLine($"[Serial Exception]: {ex.Message}");
    }
};

try
{
    serialPort.Open();
    Console.WriteLine($"[Serial] Порт {serialPort.PortName} успешно открыт.");
}
catch (Exception ex)
{
    Console.WriteLine($"[Serial] Ошибка открытия порта: {ex.Message}. Проверьте, не занят ли порт PlatformIO.");
}

app.Run();

// --- Метод парсинга ---
MpuPayload? ParseMpuData(string line)
{
    var parts = line.Split('|');
    if (parts.Length < 2) return null;

    var dict = new Dictionary<string, float>();
    foreach (var part in parts.Skip(1))
    {
        var kv = part.Split(':');
        if (kv.Length == 2)
        {
            // ИСПРАВЛЕНИЕ: Явно указываем InvariantCulture и NumberStyles.Float
            if (float.TryParse(kv[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float val))
            {
                dict[kv[0]] = val;
            }
        }
    }

    if (!dict.ContainsKey("QW")) return null; 

    return new MpuPayload
    {
        T = dict.GetValueOrDefault("T", 0),
        AX = dict.GetValueOrDefault("AX", 0),
        AY = dict.GetValueOrDefault("AY", 0),
        AZ = dict.GetValueOrDefault("AZ", 0),
        QW = dict.GetValueOrDefault("QW", 0),
        QX = dict.GetValueOrDefault("QX", 0),
        QY = dict.GetValueOrDefault("QY", 0),
        QZ = dict.GetValueOrDefault("QZ", 0),
        R = dict.GetValueOrDefault("R", 0),
        P = dict.GetValueOrDefault("P", 0),
        Y = dict.GetValueOrDefault("Y", 0)
        
    };
}

// Класс для сериализации в JSON
public class MpuPayload
{
    public float T { get; set; }
    public float AX { get; set; }
    public float AY { get; set; }
    public float AZ { get; set; }
    public float QW { get; set; }
    public float QX { get; set; }
    public float QY { get; set; }
    public float QZ { get; set; }
    public float R { get; set; }
    public float P { get; set; }
    public float Y { get; set; }
}

// SignalR Hub
public class MpuDataHub : Hub { }