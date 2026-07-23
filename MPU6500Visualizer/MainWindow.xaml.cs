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

        public MainWindow()
        {
            InitializeComponent();
            RefreshPorts();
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
                    NewLine = "\n",  // Явно указываем разделитель строк
                    DtrEnable = true, // Включаем DTR для стабильной работы с ESP32
                    RtsEnable = true  // Включаем RTS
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

        private string _buffer = ""; // Буфер для накопления данных

        private void SerialPort_DataReceived(object sender, SerialDataReceivedEventArgs e)
        {
            if (!_isConnected || _serialPort == null) return;

            try
            {
                // Читаем все доступные данные и добавляем в буфер
                _buffer += _serialPort.ReadExisting();
                
                // Список полных строк для обработки
                List<string> completeLines = new List<string>();
                
                // Извлекаем полные строки из буфера
                int newlineIndex;
                while ((newlineIndex = _buffer.IndexOf('\n')) >= 0)
                {
                    // Извлекаем строку до символа \n
                    string line = _buffer.Substring(0, newlineIndex).Trim();
                    
                    // Удаляем обработанную часть из буфера (включая \n)
                    _buffer = _buffer.Substring(newlineIndex + 1);
                    
                    // Добавляем только непустые строки
                    if (!string.IsNullOrEmpty(line))
                    {
                        completeLines.Add(line);
                    }
                }
                
                // Обрабатываем все полные строки в UI-потоке за один вызов
                if (completeLines.Count > 0)
                {
                    Dispatcher.Invoke(() =>
                    {
                        // Обрабатываем только последнюю строку (самую свежую)
                        // Это предотвращает "запаздывание" визуализации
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

        // Вспомогательный метод для извлечения числа из строки вида "QW:0.0056"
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
            // Всегда показываем сырую строку
            RawDataText.Text = line;

            // Проверяем, что это строка с данными
            if (!line.StartsWith("DATA"))
            {
                return; // Игнорируем служебные сообщения, если они есть
            }

            string[] parts = line.Split('|');
            
            // Ожидаем 12 элементов: DATA | T | AX | AY | AZ | QW | QX | QY | QZ | R | P | Y
            if (parts.Length >= 12)
            {
                // Извлекаем значения с помощью нашего умного парсера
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

                // Красивый вывод распознанных данных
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

                // КОНВЕРТАЦИЯ КВАТЕРНИОНА: [W, X, Y, Z] (от ESP) -> [X, Y, Z, W] (требование WPF/Helix)
                Quaternion quaternion = new Quaternion(qx, qy, -qz, qw);
                
                // Применение вращения к 3D-модели
                BoardModelGroup.Transform = new RotateTransform3D(new QuaternionRotation3D(quaternion));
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