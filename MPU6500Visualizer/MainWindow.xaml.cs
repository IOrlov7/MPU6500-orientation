using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO.Ports;
using System.Windows;
using System.Windows.Media.Media3D;

namespace MPU6500Visualizer
{
    public partial class MainWindow : Window
    {
        private SerialPort _serialPort;
        private bool _isConnected = false;
        private int _successCount = 0;

        // --- НОВЫЕ ПОЛЯ ---
        private RotateTransform3D _boardRotateTransform;
        private Quaternion _currentQuat = new Quaternion(0, 0, 0, 1); // Для сглаживания
        private readonly Quaternion _initialCorrectionQuat; // Кватернион для коррекции осей
        private readonly double _smoothingFactor = 0.6; // Коэффициент сглаживания (0.0 - макс, 1.0 - мин)
        // --- КОНЕЦ НОВЫХ ПОЛЕЙ ---

        public MainWindow()
        {
            InitializeComponent();
            RefreshPorts();

            // --- ИНИЦИАЛИЗАЦИЯ ТРАНСФОРМАЦИИ И КВАТЕРНИОНА КОРРЕКЦИИ ---
            // Создаем трансформацию заранее
            _boardRotateTransform = new RotateTransform3D(new QuaternionRotation3D(_currentQuat));

            // Привязываем трансформацию к ModelVisual3D в XAML (BoardModelGroup)
            BoardModelGroup.Transform = _boardRotateTransform;

            // --- НАСТРОЙКА КОРРЕКЦИИ ОСЕЙ ---
            // Подберите ось и угол поворота.
            // Пример: если плата физически лежит Z-вверх, а в WPF "вверх" - Y, то:
            // Поворот на 90 градусов вокруг оси X выровняет Z датчика с Y WPF.
            var correctionAxis = new Vector3D(1, 0, 0); // Ось X
            double correctionAngle = 90.0;             // Угол
            _initialCorrectionQuat = new Quaternion(correctionAxis, correctionAngle);
            // -------------------
        }

        private void RefreshPorts()
        {
            PortComboBox.Items.Clear();
            foreach (string port in SerialPort.GetPortNames())
            {
                PortComboBox.Items.Add(port);
            }
            if (PortComboBox.Items.Count > 0)
                PortComboBox.SelectedIndex = 0;
        }

        private void ConnectButton_Click(object sender, RoutedEventArgs e)
        {
            string portName = PortComboBox.SelectedItem?.ToString();
            if (string.IsNullOrEmpty(portName))
            {
                MessageBox.Show("Выберите COM-порт!");
                return;
            }

            try
            {
                _serialPort = new SerialPort(portName, 115200)
                {
                    ReadTimeout = 1000,
                    WriteTimeout = 1000,
                    NewLine = "\n",
                    DtrEnable = true,
                    RtsEnable = true
                };
                _serialPort.DataReceived += SerialPort_DataReceived;
                _serialPort.Open();
                
                _isConnected = true;
                UpdateUIState(true);
                StatusText.Text = $"Статус: Подключено к {portName}";
                StatusText.Foreground = System.Windows.Media.Brushes.Green;
                _successCount = 0;
                UpdateCounterText.Text = "Успешных обновлений: 0";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Ошибка подключения: {ex.Message}");
            }
        }

        private void DisconnectButton_Click(object sender, RoutedEventArgs e)
        {
            if (_serialPort != null && _serialPort.IsOpen)
            {
                _serialPort.DataReceived -= SerialPort_DataReceived;
                _serialPort.Close();
                _serialPort.Dispose();
                _serialPort = null;
            }
            _isConnected = false;
            UpdateUIState(false);
            StatusText.Text = "Статус: Отключено";
            StatusText.Foreground = System.Windows.Media.Brushes.Gray;
        }

        private void UpdateUIState(bool connected)
        {
            PortComboBox.IsEnabled = !connected;
            ConnectButton.IsEnabled = !connected;
            DisconnectButton.IsEnabled = connected;
        }

        private string _buffer = "";

        private void SerialPort_DataReceived(object sender, SerialDataReceivedEventArgs e)
        {
            if (!_isConnected || _serialPort == null) return;

            try
            {
                _buffer += _serialPort.ReadExisting();
                
                List<string> completeLines = new List<string>();
                
                int newlineIndex;
                while ((newlineIndex = _buffer.IndexOf('\n')) >= 0)
                {
                    string line = _buffer.Substring(0, newlineIndex).Trim();
                    _buffer = _buffer.Substring(newlineIndex + 1);
                    if (!string.IsNullOrEmpty(line))
                    {
                        completeLines.Add(line);
                    }
                }
                
                if (completeLines.Count > 0)
                {
                    Dispatcher.Invoke(() =>
                    {
                        ProcessData(completeLines[completeLines.Count - 1]);
                    });
                }
            }
            catch (Exception ex)
            {
                Dispatcher.Invoke(() =>
                {
                    StatusText.Text = $"Ошибка чтения: {ex.Message}";
                    StatusText.Foreground = System.Windows.Media.Brushes.Red;
                });
            }
        }

        private float GetFloatValue(string labeledValue)
        {
            int colonIndex = labeledValue.IndexOf(':');
            if (colonIndex >= 0 && colonIndex < labeledValue.Length - 1)
            {
                string numStr = labeledValue.Substring(colonIndex + 1);
                if (float.TryParse(numStr, NumberStyles.Float, CultureInfo.InvariantCulture, out float result))
                {
                    return result;
                }
            }
            return 0f;
        }

        private void ProcessData(string line)
        {
            RawDataText.Text = line;

            if (!line.StartsWith("DATA"))
            {
                return;
            }

            string[] parts = line.Split('|');
            
            if (parts.Length >= 12)
            {
                float t  = GetFloatValue(parts[1]);
                float ax = GetFloatValue(parts[2]);
                float ay = GetFloatValue(parts[3]);
                float az = GetFloatValue(parts[4]);
                
                float qw = GetFloatValue(parts[5]);
                float qx = GetFloatValue(parts[6]);
                float qy = GetFloatValue(parts[7]);
                float qz = GetFloatValue(parts[8]);
                
                float r = GetFloatValue(parts[9]);
                float p = GetFloatValue(parts[10]);
                float y = GetFloatValue(parts[11]);

                _successCount++;
                UpdateCounterText.Text = $"Успешных обновлений: {_successCount}";
                StatusText.Text = "Статус: Данные принимаются и обрабатываются";
                StatusText.Foreground = System.Windows.Media.Brushes.Green;

                DataText.Foreground = System.Windows.Media.Brushes.Black;
                DataText.Text = $"Время: {t:F1} мс\n\n" +
                                $"Акселерометр:\n" +
                                $"  X: {ax,7:F2}\n" +
                                $"  Y: {ay,7:F2}\n" +
                                $"  Z: {az,7:F2}\n\n" +
                                $"Углы Эйлера (градусы):\n" +
                                $"  Roll : {r,7:F1}°\n" +
                                $"  Pitch: {p,7:F1}°\n" +
                                $"  Yaw  : {y,7:F1}°";

                // --- ОБНОВЛЕННАЯ ЛОГИКА ПРИМЕНЕНИЯ КВАТЕРНИОНА ---
                // 1. КОНВЕРТАЦИЯ: [W, X, Y, Z] (от ESP) -> [X, Y, Z, W] (WPF)
                // Используем вашу оригинальную строку, но добавим коррекцию оси Z
                // В оригинале было: new Quaternion(qx, qy, -qz, qw)
                // Это тоже может быть частью "калибровки" осей в пространстве.
                // Я оставлю это как есть, но вы можете регулировать знаки здесь или в коррекции.
                Quaternion rawQuat = new Quaternion(qx, qy, -qz, qw); 

                // 2. ПРИМЕНЕНИЕ КОРРЕКЦИИ ОСЕЙ: Умножаем кватернион датчика на кватернион коррекции
                // Порядок: _initialCorrectionQuat * rawQuat
                Quaternion correctedQuat = _initialCorrectionQuat * rawQuat;

                // 3. ЭКСПОНЕНЦИАЛЬНОЕ СГЛАЖИВАНИЕ (SLERP)
                // Это сглаживает резкие скачки и дрожание
                _currentQuat = Quaternion.Slerp(_currentQuat, correctedQuat, _smoothingFactor);

                // 4. ПРИМЕНЕНИЕ ТРАНСФОРМАЦИИ К МОДЕЛИ
                // Обновляем кватернион внутри уже привязанной трансформации
                if (_boardRotateTransform.Rotation is QuaternionRotation3D rotation3D)
                {
                    rotation3D.Quaternion = _currentQuat;
                }
                // ----------------------------------------
            }
            else
            {
                DataText.Text = $"⚠️ Ошибка формата!\nОжидалось 12 элементов, получено: {parts.Length}";
                DataText.Foreground = System.Windows.Media.Brushes.Red;
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            DisconnectButton_Click(this, new RoutedEventArgs());
            base.OnClosed(e);
        }
    }
}