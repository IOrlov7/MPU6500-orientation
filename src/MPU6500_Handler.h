#ifndef MPU6500_HANDLER_H
#define MPU6500_HANDLER_H

#include <Arduino.h>
#include <Wire.h>
#include "mpu6500.h" // Из библиотеки bolderflight/invensense-imu
#include "DataBlock.h"

class MPU6500_Handler {
private:
    bfs::Mpu6500 imu;
    TwoWire* i2cBus;
    uint8_t i2cAddress;

public:
    MPU6500_Handler(TwoWire& wire = Wire, uint8_t addr = 0x68);
    
    // Инициализация шины и датчика
    bool begin();
    
    // Функция калибровки (сбор смещений в покое)
    bool calibrate(uint16_t samples = 500);
    
    // Функция чтения данных с применением калибровки
    bool readData();
};

#endif // MPU6500_HANDLER_H