#include <Arduino.h>
#include <WiFi.h>
#include <WiFiUdp.h>
#include <Preferences.h>
#include "MPU6500_Handler.h"
#include "Orientation_Handler.h"

const char* defaultApSSID = "ESP32Host";
const char* defaultApPassword = "12345678";

enum WifiMode { MODE_AP, MODE_STA, MODE_SERIAL_ONLY };
WifiMode currentMode = MODE_SERIAL_ONLY;
String currentStaSSID = "";
String currentStaPassword = "";

WiFiUDP udp;
const uint16_t udpPort = 8888;
IPAddress targetIP;
bool userSetTargetIP = false; // Флаг: пользователь установил IP вручную

TwoWire wire = TwoWire(0);
MPU6500_Handler imuHandler(wire, 0x68);
Orientation_Handler orientationHandler(100.0f);

Preferences preferences;

unsigned long lastTransmitTime = 0;
String serialCommand = "";
bool serialOutputEnabled = true;

unsigned long sendErrorCount = 0;
unsigned long sendSuccessCount = 0;

void switchToAP() {
    Serial.println("\n[MODE] Switching to Access Point (AP) mode...");
    
    WiFi.disconnect(true);
    delay(500);
    
    WiFi.mode(WIFI_AP);
    WiFi.softAPConfig(IPAddress(192, 168, 4, 1), IPAddress(192, 168, 4, 1), IPAddress(255, 255, 255, 0));
    
    bool success = WiFi.softAP(defaultApSSID, defaultApPassword, 6, false, 2);
    
    if (success) {
        Serial.println("[OK] AP started successfully!");
        Serial.print("     SSID:     "); Serial.println(defaultApSSID);
        Serial.print("     Password: "); Serial.println(defaultApPassword);
        Serial.print("     IP:       "); Serial.println(WiFi.softAPIP());
        
        currentMode = MODE_AP;
        
        // Устанавливаем targetIP только если пользователь не задал свой
        if (!userSetTargetIP) {
            targetIP = IPAddress(192, 168, 4, 255);
        }
        
        udp.stop();
        udp.begin(udpPort);
        Serial.printf("[OK] UDP on port %d, target: %s\n", udpPort, targetIP.toString().c_str());
        
        serialOutputEnabled = false;
        sendErrorCount = 0;
        sendSuccessCount = 0;
        
        Serial.println(">>> MODE: AP (UDP streaming) <<<\n");
    } else {
        Serial.println("[ERROR] Failed to start AP!");
    }
}

void switchToSTA(const char* ssid, const char* password) {
    Serial.println("\n[MODE] Switching to Station (STA) mode...");
    Serial.print("Connecting to: "); Serial.println(ssid);
    
    WiFi.disconnect(true);
    delay(500);
    
    WiFi.mode(WIFI_STA);
    WiFi.begin(ssid, password);
    
    int attempts = 0;
    while (WiFi.status() != WL_CONNECTED && attempts < 40) {
        delay(250);
        Serial.print(".");
        attempts++;
    }
    
    if (WiFi.status() == WL_CONNECTED) {
        Serial.println("\n[OK] Connected to Wi-Fi!");
        Serial.print("     IP: "); Serial.println(WiFi.localIP());
        
        currentMode = MODE_STA;
        currentStaSSID = ssid;
        currentStaPassword = password;
        
        // Устанавливаем targetIP только если пользователь не задал свой
        if (!userSetTargetIP) {
            IPAddress myIP = WiFi.localIP();
            IPAddress subnet = WiFi.subnetMask();
            targetIP = IPAddress(
                myIP[0] | ~subnet[0],
                myIP[1] | ~subnet[1],
                myIP[2] | ~subnet[2],
                myIP[3] | ~subnet[3]
            );
            Serial.printf("[INFO] Auto target IP: %s\n", targetIP.toString().c_str());
        } else {
            Serial.printf("[INFO] Using user-set target IP: %s\n", targetIP.toString().c_str());
        }
        
        udp.stop();
        udp.begin(udpPort);
        Serial.printf("[OK] UDP on port %d, target: %s\n", udpPort, targetIP.toString().c_str());
        
        serialOutputEnabled = false;
        sendErrorCount = 0;
        sendSuccessCount = 0;
        
        Serial.println(">>> MODE: STA (UDP streaming) <<<\n");
    } else {
        Serial.println("\n[ERROR] Failed to connect to Wi-Fi!");
        currentMode = MODE_SERIAL_ONLY;
        serialOutputEnabled = true;
    }
}

void switchToSerialOnly() {
    Serial.println("\n[MODE] Switching to Serial-only mode...");
    WiFi.disconnect(true);
    delay(500);
    WiFi.mode(WIFI_OFF);
    currentMode = MODE_SERIAL_ONLY;
    serialOutputEnabled = true;
    udp.stop();
    Serial.println(">>> MODE: Serial only <<<\n");
}

void setTargetIP(const char* ipStr) {
    int parts[4] = {0, 0, 0, 0};
    int partIndex = 0;
    String currentPart = "";
    
    for (int i = 0; i <= strlen(ipStr) && partIndex < 4; i++) {
        if (ipStr[i] == '.' || ipStr[i] == '\0') {
            parts[partIndex++] = currentPart.toInt();
            currentPart = "";
        } else {
            currentPart += ipStr[i];
        }
    }
    
    if (partIndex == 4 && parts[0] > 0) {
        targetIP = IPAddress(parts[0], parts[1], parts[2], parts[3]);
        userSetTargetIP = true; // ВАЖНО: устанавливаем флаг!
        Serial.print("[OK] Target IP set to: ");
        Serial.println(targetIP);
        Serial.println("[INFO] This IP will be used for all modes until reboot");
    } else {
        Serial.println("[ERROR] Invalid IP format. Use: IP 192.168.0.50");
    }
}

void saveSettings() {
    preferences.begin("wifi-config", false);
    preferences.putInt("mode", currentMode);
    preferences.putString("staSSID", currentStaSSID);
    preferences.putString("staPassword", currentStaPassword);
    
    // Сохраняем targetIP
    preferences.putInt("targetIP0", targetIP[0]);
    preferences.putInt("targetIP1", targetIP[1]);
    preferences.putInt("targetIP2", targetIP[2]);
    preferences.putInt("targetIP3", targetIP[3]);
    preferences.putBool("userSetIP", userSetTargetIP);
    
    preferences.end();
    Serial.println("[OK] Settings saved to NVS!");
}

void loadSettings() {
    preferences.begin("wifi-config", true);
    int savedMode = preferences.getInt("mode", MODE_SERIAL_ONLY);
    String savedSSID = preferences.getString("staSSID", "");
    String savedPassword = preferences.getString("staPassword", "");
    
    // Загружаем targetIP
    userSetTargetIP = preferences.getBool("userSetIP", false);
    if (userSetTargetIP) {
        int ip0 = preferences.getInt("targetIP0", 0);
        int ip1 = preferences.getInt("targetIP1", 0);
        int ip2 = preferences.getInt("targetIP2", 0);
        int ip3 = preferences.getInt("targetIP3", 0);
        targetIP = IPAddress(ip0, ip1, ip2, ip3);
        Serial.printf("[INFO] Loaded user-set target IP: %s\n", targetIP.toString().c_str());
    }
    
    preferences.end();
    
    if (savedMode == MODE_STA && savedSSID.length() > 0) {
        Serial.println("[INFO] Loading saved STA settings...");
        switchToSTA(savedSSID.c_str(), savedPassword.c_str());
    } else if (savedMode == MODE_AP) {
        Serial.println("[INFO] Loading saved AP settings...");
        switchToAP();
    } else {
        Serial.println("[INFO] No saved settings. Serial-only mode.");
        currentMode = MODE_SERIAL_ONLY;
        serialOutputEnabled = true;
    }
}

void printStatus() {
    Serial.println("\n=== STATUS ===");
    if (currentMode == MODE_AP) {
        Serial.println("Mode: Access Point (AP)");
        Serial.print("  SSID:     "); Serial.println(defaultApSSID);
        Serial.print("  Password: "); Serial.println(defaultApPassword);
        Serial.print("  IP:       "); Serial.println(WiFi.softAPIP());
        Serial.print("  Clients:  "); Serial.println(WiFi.softAPgetStationNum());
    } else if (currentMode == MODE_STA) {
        Serial.println("Mode: Station (STA)");
        Serial.print("  SSID:     "); Serial.println(currentStaSSID);
        Serial.print("  IP:       "); Serial.println(WiFi.localIP());
        Serial.print("  Gateway:  "); Serial.println(WiFi.gatewayIP());
        Serial.print("  Subnet:   "); Serial.println(WiFi.subnetMask());
        Serial.print("  RSSI:     "); Serial.print(WiFi.RSSI()); Serial.println(" dBm");
    } else {
        Serial.println("Mode: Serial only");
    }
    Serial.print("Target IP:     "); Serial.println(targetIP);
    Serial.print("User-set IP:   "); Serial.println(userSetTargetIP ? "YES" : "NO (auto)");
    Serial.print("UDP Port:      "); Serial.println(udpPort);
    Serial.print("Serial Output: "); Serial.println(serialOutputEnabled ? "ENABLED" : "DISABLED");
    Serial.print("UDP Send OK:   "); Serial.println(sendSuccessCount);
    Serial.print("UDP Send ERR:  "); Serial.println(sendErrorCount);
    Serial.print("Free Heap:     "); Serial.print(ESP.getFreeHeap()); Serial.println(" bytes");
    Serial.println("==============\n");
}

void processSerialCommand() {
    if (Serial.available()) {
        char c = Serial.read();
        if (c == '\n') {
            serialCommand.trim();
            
            if (serialCommand.equalsIgnoreCase("AP")) {
                switchToAP();
            } 
            else if (serialCommand.equalsIgnoreCase("STA")) {
                switchToSerialOnly();
            }
            else if (serialCommand.startsWith("STA ")) {
                String params = serialCommand.substring(4);
                int spaceIndex = params.indexOf(' ');
                if (spaceIndex > 0) {
                    String ssid = params.substring(0, spaceIndex);
                    String password = params.substring(spaceIndex + 1);
                    switchToSTA(ssid.c_str(), password.c_str());
                } else {
                    Serial.println("[ERROR] Format: STA SSID PASSWORD");
                }
            } 
            else if (serialCommand.startsWith("IP ")) {
                String ipStr = serialCommand.substring(3);
                setTargetIP(ipStr.c_str());
            }
            else if (serialCommand.equalsIgnoreCase("SERIAL")) {
                switchToSerialOnly();
            }
            else if (serialCommand.equalsIgnoreCase("SAVE")) {
                saveSettings();
            } 
            else if (serialCommand.equalsIgnoreCase("STATUS")) {
                printStatus();
            } 
            else if (serialCommand.equalsIgnoreCase("HELP")) {
                Serial.println("\n=== COMMANDS ===");
                Serial.println("AP                  - Access Point mode");
                Serial.println("STA SSID PASSWORD   - Connect to Wi-Fi");
                Serial.println("STA / SERIAL        - Serial-only mode");
                Serial.println("IP 192.168.0.50     - Set target PC IP (use BEFORE STA!)");
                Serial.println("SAVE                - Save settings to NVS");
                Serial.println("STATUS              - Show status");
                Serial.println("HELP                - This help");
                Serial.println("================\n");
            } 
            else if (serialCommand.length() > 0) {
                Serial.print("[ERROR] Unknown: "); Serial.println(serialCommand);
            }
            
            serialCommand = "";
        } else {
            serialCommand += c;
        }
    }
}

void setup() {
    Serial.begin(115200);
    delay(1000);
    Serial.println("\n=== ESP32 IMU Dynamic Wi-Fi ===");
    Serial.println("Type 'HELP' for commands.\n");

    if (!imuHandler.begin()) {
        Serial.println("[ERROR] MPU6500 init failed!");
        while (1) delay(1000);
    }
    Serial.println("[OK] MPU6500 initialized.");

    Serial.println("[...] Calibrating...");
    imuHandler.calibrate(1000);
    Serial.println("[OK] Calibration done.");

    orientationHandler.begin();
    Serial.println("[OK] Orientation filter ready.");

    loadSettings();
    Serial.println("\n>>> READY <<<\n");
}

void loop() {
    processSerialCommand();

    if (millis() - lastTransmitTime >= 10) {
        lastTransmitTime = millis();

        if (imuHandler.readData()) {
            orientationHandler.updateOrientation();

            char dataBuffer[200];
            snprintf(dataBuffer, sizeof(dataBuffer),
                "DATA|T:%.1f|AX:%.2f|AY:%.2f|AZ:%.2f|QW:%.2f|QX:%.2f|QY:%.2f|QZ:%.2f|R:%.1f|P:%.1f|Y:%.1f\n",
                l_mpuData.temperature,
                l_mpuData.accelX, l_mpuData.accelY, l_mpuData.accelZ,
                l_mpuData.quatW, l_mpuData.quatX, l_mpuData.quatY, l_mpuData.quatZ,
                l_mpuData.roll, l_mpuData.pitch, l_mpuData.yaw);

            if (currentMode == MODE_AP || currentMode == MODE_STA) {
                udp.beginPacket(targetIP, udpPort);
                udp.print(dataBuffer);
                int result = udp.endPacket();
                
                if (result == 1) {
                    sendSuccessCount++;
                } else {
                    sendErrorCount++;
                    if (sendErrorCount % 50 == 1) {
                        Serial.printf("[WARN] UDP send error #%lu (target: %s)\n", 
                            sendErrorCount, targetIP.toString().c_str());
                        Serial.println("[HINT] Try: IP <your_pc_ip>");
                    }
                }
            } else if (serialOutputEnabled) {
                Serial.print(dataBuffer);
            }
        }
    }

    delay(1);
}