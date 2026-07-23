#include "Orientation_Handler.h"
#include <math.h> // Для sin, cos, radians

Orientation_Handler::Orientation_Handler(float freq) : sampleFreq(freq) {
}

void Orientation_Handler::begin() {
    // Инициализируем фильтр с заданной частотой выборки
    filter.begin(sampleFreq);
}

bool Orientation_Handler::updateOrientation() {
    if (l_mpuData.isError || !g_mpuData.isCalibrated) {
        return false;
    }

    // Библиотека MadgwickAHRS требует гироскоп в градусах/сек!
    float gx_dps = degrees(l_mpuData.gyroX);
    float gy_dps = degrees(l_mpuData.gyroY);
    float gz_dps = degrees(l_mpuData.gyroZ);

    // updateIMU используется для систем без магнитометра (6 DOF)
    // Передаем: gyro (dps), accel (любые единицы, они нормализуются)
    filter.updateIMU(gx_dps, gy_dps, gz_dps,
                     l_mpuData.accelX, l_mpuData.accelY, l_mpuData.accelZ);

    // Получаем углы (библиотека возвращает их в градусах)
    l_mpuData.roll  = filter.getRoll();
    l_mpuData.pitch = filter.getPitch();
    l_mpuData.yaw   = filter.getYaw();

    // Вычисляем кватернион из углов Эйлера (формула ZYX)
    // Так как в библиотеке Arduino нет публичного геттера кватернионов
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

    return true;
}