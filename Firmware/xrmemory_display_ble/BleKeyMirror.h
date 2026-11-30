#pragma once
#include <ArduinoBLE.h>
#include <string.h>

static BLEService keyService("6f4b3a10-2d21-4c15-a6d3-786d656d6f72");
static BLECharacteristic keyEvent("6f4b3a11-2d21-4c15-a6d3-786d656d6f72", BLERead | BLENotify, 4, true);
static bool bleMirrorReady = false;
static uint16_t bleKeySequence = 0;

inline int bleKeyId(const char *message) {
  if (!message || strncmp(message, "KEY:", 4) != 0) return 0;
  const char *digits = message + 4;
  const size_t count = strlen(digits);
  if (count < 1 || count > 2 || digits[0] == '0') return 0;
  int id = 0;
  for (size_t i = 0; i < count; ++i) {
    if (digits[i] < '0' || digits[i] > '9') return 0;
    id = id * 10 + digits[i] - '0';
  }
  return id >= 1 && id <= 45 ? id : 0;
}
inline void beginBleMirror() {
  // WiFiS3 is initialized first; the UNO R4 BLE transport shares its AT modem.
  if (!BLE.begin()) { Serial.println("BLE INIT FAILED; check ESP32-S3 firmware (0.2.0+) / Wi-Fi display continues"); return; }
  BLE.setLocalName("XRMemory-R4");
  BLE.setDeviceName("XRMemory-R4");
  BLE.setAdvertisedService(keyService);
  keyService.addCharacteristic(keyEvent);
  BLE.addService(keyService);
  const uint8_t initial[4] = {1, 0, 0, 0};
  keyEvent.writeValue(initial, sizeof(initial));
  bleMirrorReady = BLE.advertise();
  Serial.println(bleMirrorReady ? "BLE READY: XRMemory-R4" : "BLE ADVERTISE FAILED");
}
inline void pollBleMirror() { if (bleMirrorReady) BLE.poll(); }
inline void mirrorKeyToBle(const char *message) {
  const int id = bleKeyId(message);
  if (!bleMirrorReady || !id) return;
  ++bleKeySequence;
  const uint8_t packet[4] = {1, (uint8_t)id, (uint8_t)bleKeySequence, (uint8_t)(bleKeySequence >> 8)};
  // shortcut: notifications have no offline replay; the PC detects sequence gaps after subscribing.
  if (keyEvent.subscribed() && !keyEvent.writeValue(packet, sizeof(packet))) Serial.println("BLE KEY notify failed");
}
