#ifndef ORIENTATION_HANDLER_H
#define ORIENTATION_HANDLER_H

#include <Arduino.h>
#include <MadgwickAHRS.h> // Подключаем библиотеку Arduino
#include "DataBlock.h"

class Orientation_Handler {
private:
    Madgwick filter;
    float sampleFreq; // Частота обновления фильтра (Гц)

public:
    // По умолчанию предполагаем частоту 100 Гц (delay(10) в loop)
    Orientation_Handler(float freq = 100.0f); 
    
    void begin();
    bool updateOrientation();
};

#endif // ORIENTATION_HANDLER_H