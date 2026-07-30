#include "MPU6500_Handler.h" // Подключаем заголовок, чтобы знать о g_mpuData, l_mpuData, MPU6500_Handler
#include "Orientation_Handler.h"
#include <math.h>

static unsigned long lastUpdateTime = 0;

// Конструктор принимает только частоту. Фильтр создается со значениями по умолчанию.
Orientation_Handler::Orientation_Handler(float freq) : sampleFreq(freq)
{
}

void Orientation_Handler::begin()
{
    // 1. Инициализируем фильтр с заданной частотой
    filter.begin(sampleFreq);

    // 2. ПРАВИЛЬНЫЙ СПОСОБ задания beta в стандартной библиотеке MadgwickAHRS:
    // beta управляет скоростью коррекции от акселерометра.
    // 0.04f - отличный баланс для 100 Гц: достаточно быстро гасит дрейф, но не дергается от шума.
    // filter.beta = 0.04f;

    lastUpdateTime = micros();
}

bool Orientation_Handler::updateOrientation()
{
    if (l_mpuData.isError || !g_mpuData.isCalibrated)
    {
        return false;
    }

    // Вычисляем реальный dt между вызовами (в секундах)
    unsigned long currentTime = micros();
    float actualDt = (currentTime - lastUpdateTime) / 1000000.0f;
    lastUpdateTime = currentTime;

    // Ограничиваем dt для стабильности фильтра (от 5мс до 50мс)
    if (actualDt < 0.005f)
        actualDt = 0.005f;
    if (actualDt > 0.05f)
        actualDt = 0.05f;

    // Библиотека MadgwickAHRS требует гироскоп в градусах/сек!
    float gx_dps = degrees(l_mpuData.gyroX);
    float gy_dps = degrees(l_mpuData.gyroY);
    float gz_dps = degrees(l_mpuData.gyroZ);

    // updateIMU используется для систем без магнитометра (6 DOF)
    filter.updateIMU(gx_dps, gy_dps, gz_dps,
                     l_mpuData.accelX, l_mpuData.accelY, l_mpuData.accelZ);

    // Получаем углы (библиотека возвращает их в градусах)
    l_mpuData.roll = filter.getRoll();
    l_mpuData.pitch = filter.getPitch();
    l_mpuData.yaw = filter.getYaw();

    // Вычисляем кватернион из углов Эйлера (формула ZYX)
    float cy = cos(radians(l_mpuData.yaw) * 0.5f);
    float sy = sin(radians(l_mpuData.yaw) * 0.5f);
    float cp = cos(radians(l_mpuData.pitch) * 0.5f);
    float sp = sin(radians(l_mpuData.pitch) * 0.5f);
    float cr = cos(radians(l_mpuData.roll) * 0.5f);
    float sr = sin(radians(l_mpuData.roll) * 0.5f);

    l_mpuData.quatW = cr * cp * cy + sr * sp * sy;
    l_mpuData.quatX = sr * cp * cy - cr * sp * sy;
    l_mpuData.quatY = cr * sp * cy + sr * cp * sy;
    l_mpuData.quatZ = cr * cp * sy - sr * sp * cy;

    return true; // Добавим возврат true для ясности
}

// --- УДАЛЕНО: Ниже находились дублирующие определения ---
// GlobalDataBlock g_mpuData;
// LocalDataBlock l_mpuData;
// MPU6500_Handler::MPU6500_Handler(...)
// bool MPU6500_Handler::begin()
// void MPU6500_Handler::writeHardwareOffsets(...)
// bool MPU6500_Handler::calibrate(...)
// bool MPU6500_Handler::readData()
// --- КОНЕЦ УДАЛЕНИЯ ---