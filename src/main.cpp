#include <Arduino.h>
#include "MPU6500_Handler.h"
#include "Orientation_Handler.h"

MPU6500_Handler mpuHandler(Wire, 0x68);
Orientation_Handler orientationHandler(100.0f); // Явно указываем 100 Гц

void setup() {
    Serial.begin(115200);
    delay(1000);
    
    if (mpuHandler.begin()) {
        Serial.println("MPU6500: OK. Калибровка...");
        mpuHandler.calibrate(500);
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
            // Углы R, P, Y уже в градусах!
            Serial.printf("DATA|T:%.1f|AX:%.2f|AY:%.2f|AZ:%.2f|"
                          "QW:%.4f|QX:%.4f|QY:%.4f|QZ:%.4f|"
                          "R:%.1f|P:%.1f|Y:%.1f\n",
                          l_mpuData.temperature,
                          l_mpuData.accelX, l_mpuData.accelY, l_mpuData.accelZ,
                          l_mpuData.quatW, l_mpuData.quatX, l_mpuData.quatY, l_mpuData.quatZ,
                          l_mpuData.roll, l_mpuData.pitch, l_mpuData.yaw);
        }
    }
    
    // Задержка 10мс = 100Гц. Это должно совпадать с sampleFreq в Orientation_Handler!
    delay(10); 
}