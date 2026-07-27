#include <Arduino.h>
#include "MPU6500_Handler.h"
#include "Orientation_Handler.h"

MPU6500_Handler mpuHandler(Wire, 0x68);
Orientation_Handler orientationHandler(100.0f); // Явно указываем 100 Гц

void setup() {
    Serial.begin(115200);
    delay(1000);
    
    Serial.println("=== НАЧАЛО КАЛИБРОВКИ ===");
    Serial.println("Положите датчик на ровную поверхность и НЕ ДВИГАЙТЕ!");
    delay(2000); // Даём время убрать руки
    
    if (mpuHandler.begin()) {
        Serial.println("MPU6500: OK. Калибровка...");
        mpuHandler.calibrate(500);
        Serial.println("Калибровка завершена!");
    } else {
        Serial.println("MPU6500: FAIL");
        while (1) { delay(1000); }
    }
    
    orientationHandler.begin();
    Serial.println("Система готова. Передача данных...");
}

void loop() {
    if (mpuHandler.readData()) {
        if (orientationHandler.updateOrientation()) {
            Serial.printf("DATA|T:%.1f|AX:%.2f|AY:%.2f|AZ:%.2f|"
                          "QW:%.4f|QX:%.4f|QY:%.4f|QZ:%.4f|"
                          "R:%.1f|P:%.1f|Y:%.1f\n",
                          l_mpuData.temperature,
                          l_mpuData.accelX, l_mpuData.accelY, l_mpuData.accelZ,
                          l_mpuData.quatW, l_mpuData.quatX, l_mpuData.quatY, l_mpuData.quatZ,
                          l_mpuData.roll, l_mpuData.pitch, l_mpuData.yaw);
        } else {
            // Если orientation не обновился, мы хотя бы узнаем почему
            Serial.println("DEBUG: Orientation update failed (check isCalibrated or isError)");
        }
    } else {
        Serial.println("DEBUG: MPU read failed");
    }
    
    delay(10); 
}