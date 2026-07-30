using System;
using System.Globalization;
using System.IO.Ports;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace MPU6500Visualizer
{
    public partial class MainWindow : Window
    {
        private SerialPort? _serialPort;
        private UdpClient? _udpClient;
        private bool _isConnected = false;
        private string _latestDataPacket = string.Empty;
        private readonly object _dataLock = new object();

        private int _successCount = 0;
        private readonly Quaternion _axisCorrectionQuat;
        private string _comBuffer = "";
        private string _latestComData = string.Empty;
        private readonly object _comDataLock = new object();
        private DateTime _lastUIUpdate = DateTime.MinValue;

        public MainWindow()
        {
            InitializeComponent();

            BoardModelGroup.Transform = new RotateTransform3D(new QuaternionRotation3D(new Quaternion(0, 0, 0, 1)));
            _axisCorrectionQuat = new Quaternion(new Vector3D(0, 0, 1), 90.0);

            CompositionTarget.Rendering += OnRenderingUpdate;
            RefreshPorts();
        }

        // ═══════════════════════════════════════════
        // 1. ПЕРЕКЛЮЧЕНИЕ ТИПА ПОДКЛЮЧЕНИЯ
        // ═══════════════════════════════════════════
        private void ConnectionType_Changed(object sender, RoutedEventArgs e)
        {
            // Показываем поля SSID/пароль только если выбран режим "Подключиться к Wi-Fi сети"
            if (PanelWifiNet != null)
            {
                PanelWifiNet.Visibility = (RadioWifiNet.IsChecked == true) ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private void RefreshPorts_Click(object sender, RoutedEventArgs e) => RefreshPorts();

        private void RefreshPorts()
        {
            PortComboBox.Items.Clear();
            foreach (string port in SerialPort.GetPortNames())
            {
                PortComboBox.Items.Add(port);
            }
            if (PortComboBox.Items.Count > 0) PortComboBox.SelectedIndex = 0;
        }

        // ═══════════════════════════════════════════
        // 2. АВТОМАТИЧЕСКОЕ ОПРЕДЕЛЕНИЕ IP ПК
        // ═══════════════════════════════════════════
        private string GetMyIPAddress()
        {
            try
            {
                // Получаем все сетевые интерфейсы
                var networkInterfaces = NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                               n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                    .OrderByDescending(n => n.Speed) // Приоритет быстрым интерфейсам
                    .ToList();

                foreach (var ni in networkInterfaces)
                {
                    var props = ni.GetIPProperties();

                    // Ищем IPv4 адрес
                    foreach (var addr in props.UnicastAddresses)
                    {
                        if (addr.Address.AddressFamily == AddressFamily.InterNetwork)
                        {
                            string ip = addr.Address.ToString();

                            // Пропускаем виртуальные адаптеры (VPN, Hyper-V и т.д.)
                            if (ni.Description.Contains("Virtual") ||
                                ni.Description.Contains("VPN") ||
                                ni.Description.Contains("TAP") ||
                                ni.Description.Contains("Hyper-V"))
                            {
                                continue;
                            }

                            // Возвращаем первый найденный реальный IPv4
                            return ip;
                        }
                    }
                }

                // Fallback: используем DNS
                var host = Dns.GetHostEntry(Dns.GetHostName());
                foreach (var ip in host.AddressList)
                {
                    if (ip.AddressFamily == AddressFamily.InterNetwork)
                    {
                        return ip.ToString();
                    }
                }
            }
            catch (Exception ex)
            {
                AppendToLog($"[ОШИБКА] Не удалось определить IP: {ex.Message}");
            }

            return "";
        }

        // ═══════════════════════════════════════════
        // 3. ПОДКЛЮЧЕНИЕ / ОТКЛЮЧЕНИЕ
        // ═══════════════════════════════════════════
        private async void ConnectButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isConnected) return;

            try
            {
                if (RadioCom.IsChecked == true)
                {
                    // === РЕЖИМ COM-ПОРТ ===
                    string? selectedPort = PortComboBox.SelectedItem?.ToString();
                    if (string.IsNullOrEmpty(selectedPort))
                    {
                        MessageBox.Show("Выберите COM-порт!");
                        return;
                    }

                    _serialPort = new SerialPort(selectedPort, 115200);
                    _serialPort.DataReceived += SerialPort_DataReceived;
                    _serialPort.Open();
                    StatusText.Text = "Подключено к COM-порту";
                }
                else if (RadioWifiHost.IsChecked == true)
                {
                    // === РЕЖИМ ESP32 КАК ТОЧКА ДОСТУПА ===
                    string? selectedPort = PortComboBox.SelectedItem?.ToString();
                    if (string.IsNullOrEmpty(selectedPort))
                    {
                        MessageBox.Show("Выберите COM-порт для отправки команд на ESP32!");
                        return;
                    }

                    StatusText.Text = "Открытие COM-порта...";
                    _serialPort = new SerialPort(selectedPort, 115200);
                    _serialPort.DataReceived += SerialPort_DataReceived;
                    _serialPort.Open();
                    AppendToLog("[INFO] COM-порт открыт");

                    SendCommandToESP("AP");
                    StatusText.Text = "ESP32 переключается в режим AP...";
                    AppendToLog("[INFO] Команда 'AP' отправлена");

                    await Task.Delay(3000);

                    _udpClient = new UdpClient(new IPEndPoint(IPAddress.Any, 8888));
                    StatusText.Text = "Wi-Fi AP активен. Подключите ПК к сети ESP32Host";
                    AppendToLog("[OK] UDP слушатель запущен на порту 8888");
                    AppendToLog("[INFO] Подключите ПК к Wi-Fi сети 'ESP32Host' (пароль: 12345678)");
                    _ = Task.Run(ReceiveUdpDataAsync);
                }
                else if (RadioWifiNet.IsChecked == true)
                {
                    // === РЕЖИМ СУЩЕСТВУЮЩАЯ WI-FI СЕТЬ ===
                    string? selectedPort = PortComboBox.SelectedItem?.ToString();
                    if (string.IsNullOrEmpty(selectedPort))
                    {
                        MessageBox.Show("Выберите COM-порт для отправки команд на ESP32!");
                        return;
                    }

                    string ssid = TxtSSID.Text.Trim();
                    string password = TxtPassword.Text.Trim();
                    if (string.IsNullOrEmpty(ssid) || string.IsNullOrEmpty(password))
                    {
                        MessageBox.Show("Введите SSID и пароль Wi-Fi сети!");
                        return;
                    }

                    StatusText.Text = "Открытие COM-порта...";
                    _serialPort = new SerialPort(selectedPort, 115200);
                    _serialPort.DataReceived += SerialPort_DataReceived;
                    _serialPort.Open();
                    AppendToLog("[INFO] COM-порт открыт");

                    string myIP = GetMyIPAddress();
                    if (string.IsNullOrEmpty(myIP))
                    {
                        MessageBox.Show("Не удалось определить IP компьютера!\nПроверьте сетевое подключение.");
                        _serialPort.Close();
                        _serialPort.Dispose();
                        _serialPort = null;
                        return;
                    }

                    AppendToLog($"[INFO] IP ПК: {myIP}");

                    SendCommandToESP($"IP {myIP}");
                    StatusText.Text = "Установка IP на ESP32...";
                    AppendToLog($"[INFO] Команда 'IP {myIP}' отправлена");

                    await Task.Delay(1000);

                    SendCommandToESP($"STA {ssid} {password}");
                    StatusText.Text = "ESP32 подключается к Wi-Fi...";
                    AppendToLog($"[INFO] Команда 'STA {ssid} {password}' отправлена");

                    await Task.Delay(4000);

                    SendCommandToESP("SAVE");
                    AppendToLog("[INFO] Команда 'SAVE' отправлена");

                    _udpClient = new UdpClient(new IPEndPoint(IPAddress.Parse(myIP), 8888));
                    StatusText.Text = "Wi-Fi активен. Ожидание данных...";
                    AppendToLog($"[OK] UDP слушатель запущен на {myIP}:8888");
                    _ = Task.Run(ReceiveUdpDataAsync);
                }

                _isConnected = true;
                UpdateUIState(true);
                StatusText.Foreground = Brushes.Green;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Ошибка подключения: {ex.Message}");
                AppendToLog($"[ОШИБКА] {ex.Message}");
                _isConnected = false;
            }
        }

        private void DisconnectButton_Click(object sender, RoutedEventArgs e)
        {
            _isConnected = false;

            if (_serialPort != null)
            {
                try
                {
                    _serialPort.DataReceived -= SerialPort_DataReceived;
                    _serialPort.ReadTimeout = 100;
                    _serialPort.WriteTimeout = 100;

                    Task.Run(() =>
                    {
                        try
                        {
                            if (_serialPort.IsOpen)
                            {
                                _serialPort.DiscardInBuffer();
                                _serialPort.DiscardOutBuffer();
                                _serialPort.Close();
                            }
                            _serialPort.Dispose();
                        }
                        catch { }
                        _serialPort = null;
                    });
                }
                catch { }
            }

            if (_udpClient != null)
            {
                try { _udpClient.Close(); } catch { }
                _udpClient = null;
            }

            lock (_dataLock) _latestDataPacket = string.Empty;
            lock (_comDataLock) _latestComData = string.Empty;
            _comBuffer = "";

            UpdateUIState(false);
            StatusText.Text = "Отключено";
            StatusText.Foreground = Brushes.Gray;
        }

        private void UpdateUIState(bool connected)
        {
            ConnectButton.Visibility = connected ? Visibility.Collapsed : Visibility.Visible;
            DisconnectButton.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;
            PortComboBox.IsEnabled = !connected;
            RadioCom.IsEnabled = !connected;
            RadioWifiHost.IsEnabled = !connected;
            RadioWifiNet.IsEnabled = !connected;
        }

        // ═══════════════════════════════════════════
        // 4. УПРАВЛЕНИЕ ESP32
        // ═══════════════════════════════════════════
        private void SendCommandToESP(string command)
        {
            if (_serialPort == null || !_serialPort.IsOpen)
            {
                AppendToLog("[ОШИБКА] COM-порт не открыт!");
                return;
            }

            try
            {
                _serialPort.WriteLine(command);
                AppendToLog($">>> {command}");
            }
            catch (Exception ex)
            {
                AppendToLog($"[ОШИБКА ОТПРАВКИ] {ex.Message}");
            }
        }

        private void BtnSwitchAP_Click(object sender, RoutedEventArgs e) => SendCommandToESP("AP");
        private void BtnStatus_Click(object sender, RoutedEventArgs e) => SendCommandToESP("STATUS");
        private void BtnSave_Click(object sender, RoutedEventArgs e) => SendCommandToESP("SAVE");

        private void BtnSwitchSTA_Click(object sender, RoutedEventArgs e)
        {
            string ssid = TxtSSID.Text.Trim();
            string password = TxtPassword.Text.Trim();

            if (string.IsNullOrEmpty(ssid) || string.IsNullOrEmpty(password))
            {
                MessageBox.Show("Введите SSID и пароль!", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            SendCommandToESP($"STA {ssid} {password}");
        }

        private void BtnSendCommand_Click(object sender, RoutedEventArgs e)
        {
            string command = TxtCommand.Text.Trim();
            if (!string.IsNullOrEmpty(command))
            {
                SendCommandToESP(command);
                TxtCommand.Clear();
            }
        }

        private void TxtCommand_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                BtnSendCommand_Click(sender, e);
            }
        }

        private void BtnClearLog_Click(object sender, RoutedEventArgs e)
        {
            TxtESPLog.Clear();
        }

        private void AppendToLog(string message)
        {
            Dispatcher.Invoke(() =>
            {
                try
                {
                    if (TxtESPLog.Text.Length > 10000)
                    {
                        TxtESPLog.Text = TxtESPLog.Text.Substring(TxtESPLog.Text.Length - 5000);
                    }

                    TxtESPLog.AppendText(message + "\n");
                    TxtESPLog.ScrollToEnd();
                }
                catch { }
            });
        }

        // ═══════════════════════════════════════════
        // 5. ПРИЕМ ДАННЫХ
        // ═══════════════════════════════════════════
        private void SerialPort_DataReceived(object sender, SerialDataReceivedEventArgs e)
        {
            if (!_isConnected || _serialPort == null) return;

            try
            {
                string incoming = _serialPort.ReadExisting();
                _comBuffer += incoming;

                int newlineIndex;
                while ((newlineIndex = _comBuffer.IndexOf('\n')) >= 0)
                {
                    string line = _comBuffer.Substring(0, newlineIndex).Trim();
                    _comBuffer = _comBuffer.Substring(newlineIndex + 1);

                    if (!string.IsNullOrEmpty(line))
                    {
                        if (line.StartsWith("DATA|"))
                        {
                            lock (_comDataLock)
                            {
                                _latestComData = line;
                            }
                        }
                        else
                        {
                            AppendToLog(line);
                        }
                    }
                }
            }
            catch { }
        }

        private async Task ReceiveUdpDataAsync()
        {
            AppendToLog("[DEBUG] UDP listener запущен");

            while (_isConnected && _udpClient != null)
            {
                try
                {
                    var result = await _udpClient.ReceiveAsync();
                    string data = Encoding.UTF8.GetString(result.Buffer).Trim();

                    lock (_dataLock)
                    {
                        _latestDataPacket = data;
                    }
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch
                {
                    if (!_isConnected) break;
                }
            }
        }

        private void OnRenderingUpdate(object? sender, EventArgs e)
        {
            string dataToProcess;

            // Проверяем UDP данные
            lock (_dataLock)
            {
                if (!string.IsNullOrEmpty(_latestDataPacket))
                {
                    dataToProcess = _latestDataPacket;
                    _latestDataPacket = string.Empty;
                    ProcessData(dataToProcess);
                    return;
                }
            }

            // Проверяем COM данные
            lock (_comDataLock)
            {
                if (!string.IsNullOrEmpty(_latestComData))
                {
                    dataToProcess = _latestComData;
                    _latestComData = string.Empty;
                    ProcessData(dataToProcess);
                }
            }
        }

        // ═══════════════════════════════════════════
        // 6. ПАРСИНГ И 3D
        // ═══════════════════════════════════════════
        private float GetFloatValue(string labeledValue)
        {
            int colonIndex = labeledValue.IndexOf(':');
            if (colonIndex >= 0 && colonIndex < labeledValue.Length - 1)
            {
                if (float.TryParse(labeledValue.Substring(colonIndex + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out float result))
                    return result;
            }
            return 0f;
        }

        private void ProcessData(string line)
        {
            if (!line.StartsWith("DATA")) return;

            string[] parts = line.Split('|');
            if (parts.Length < 12) return;

            float qx = GetFloatValue(parts[6]);
            float qy = GetFloatValue(parts[7]);
            float qz = GetFloatValue(parts[8]);
            float qw = GetFloatValue(parts[5]);

            Quaternion rawQuat = new Quaternion(qx, qy, -qz, qw);
            Quaternion finalQuat = _axisCorrectionQuat * rawQuat;
            BoardModelGroup.Transform = new RotateTransform3D(new QuaternionRotation3D(finalQuat));

            var now = DateTime.Now;
            if ((now - _lastUIUpdate).TotalMilliseconds > 200)
            {
                _lastUIUpdate = now;

                float t = GetFloatValue(parts[1]);
                float ax = GetFloatValue(parts[2]), ay = GetFloatValue(parts[3]), az = GetFloatValue(parts[4]);
                float r = GetFloatValue(parts[9]), p = GetFloatValue(parts[10]), y = GetFloatValue(parts[11]);

                _successCount++;
                UpdateCounterText.Text = $"Успешных обновлений: {_successCount}";
                RawDataText.Text = line;

                DataText.Text = $"T: {t:F1} мс\n\n" +
                                $"Акселерометр:\n" +
                                $"  X: {ax,7:F2}\n" +
                                $"  Y: {ay,7:F2}\n" +
                                $"  Z: {az,7:F2}\n\n" +
                                $"Углы Эйлера:\n" +
                                $"  Roll : {r,7:F1}°\n" +
                                $"  Pitch: {p,7:F1}°\n" +
                                $"  Yaw  : {y,7:F1}°";
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            if (_isConnected) DisconnectButton_Click(this, new RoutedEventArgs());
            CompositionTarget.Rendering -= OnRenderingUpdate;
            base.OnClosed(e);
        }
    }
}