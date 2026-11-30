#include <WiFiS3.h>
#include "BleKeyMirror.h"
#include <Arduino_GFX_Library.h>
#include <string.h>
#include <math.h>

// =========================
// TFT
// =========================

Arduino_DataBus *bus = new Arduino_UNOPAR8();

Arduino_GFX *gfx = new Arduino_ILI9486(
  bus, A4, 1, false
);

// =========================
// COLORS
// =========================

const uint16_t WHITE      = 0xFFFF;
const uint16_t BLACK      = 0x0000;
const uint16_t GRAY       = 0xC618;
const uint16_t YELLOW     = 0xFFE0;
const uint16_t BLUE       = 0x0357;
const uint16_t RED        = 0xD904;
const uint16_t GREEN      = 0x040B;
const uint16_t KAIST_BLUE = 0x024F;
const uint16_t KAIST_CYAN = 0x051B;

// =========================
// WIFI
// =========================

#include "wifi_secrets.h"

const IPAddress AP_IP(192, 168, 4, 1);
const uint16_t TCP_PORT = 5000;

WiFiServer server(TCP_PORT);
WiFiClient peer;

// =========================
// RECEIVE BUFFER
// =========================

char lineBuffer[80];
int linePos = 0;
bool lineOverflow = false;

// =========================
// SPLIT SCREEN KEYS
// 左: 흰색 / 오른쪽: 회색
// =========================

struct SplitKey {
  const char *command;
  const char *left;
  const char *right;
};

const SplitKey SPLIT_KEYS[] = {
  { "KEY:6",  "H",     "9"      },
  { "KEY:16", "U",     "7"      },
  { "KEY:32", "I",     "4"      },
  { "KEY:1",  "J",     "5"      },
  { "KEY:41", "R",     "6"      },
  { "KEY:22", "M",     "1"      },
  { "KEY:17", "S",     "2"      },
  { "KEY:12", "T",     "3"      },
  { "KEY:28", "N",     "_"      },
  { "KEY:33", "L",     "0"      },
  { "KEY:2",  "D",     "."      },
  { "KEY:23", "Shift", "Space"  },
  { "KEY:29", "Home",  "F+"     },
  { "KEY:3",  "End",   "F-"     },
  { "KEY:27", "PgUp",  "S up"   },
  { "KEY:37", "PgDn",  "S down" }
};

const size_t SPLIT_KEY_COUNT =
  sizeof(SPLIT_KEYS) / sizeof(SPLIT_KEYS[0]);

// =========================
// SINGLE SCREEN KEYS
//
// symbol:
// 0 = 문자
// 1 = 위 화살표
// 2 = 왼쪽 화살표
// 3 = 아래 화살표
// 4 = 오른쪽 화살표
// 5 = 반시계 원형 화살표 + 중앙 문자
// =========================

struct SingleKey {
  const char *command;
  const char *text;
  uint16_t background;
  uint16_t foreground;
  uint8_t symbol;
};

const SingleKey SINGLE_KEYS[] = {
  // 노란색 배경
  { "KEY:26", "G",        YELLOW, BLACK, 0 },
  { "KEY:36", "X",        YELLOW, BLACK, 0 },
  { "KEY:7",  "Y",        YELLOW, BLACK, 0 },
  { "KEY:42", "F",        YELLOW, BLACK, 0 },
  { "KEY:34", "",         YELLOW, BLACK, 1 },
  { "KEY:39", "",         YELLOW, BLACK, 2 },
  { "KEY:24", "",         YELLOW, BLACK, 3 },
  { "KEY:19", "",         YELLOW, BLACK, 4 },

  // 회색 배경 + 검은색 글자
  { "KEY:31", "INS",      GRAY,   BLACK, 0 },
  { "KEY:21", "DEL",      GRAY,   BLACK, 0 },
  { "KEY:5",  "ESC",      GRAY,   BLACK, 0 },
  { "KEY:18", "ENTER",    GRAY,   BLACK, 0 },
  { "KEY:45", "F1",       GRAY,   BLACK, 0 },
  { "KEY:40", "F2",       GRAY,   BLACK, 0 },
  { "KEY:25", "F3",       GRAY,   BLACK, 0 },
  { "KEY:20", "F4",       GRAY,   BLACK, 0 },
  { "KEY:15", "F5",       GRAY,   BLACK, 0 },
  { "KEY:10", "F6",       GRAY,   BLACK, 0 },
  { "KEY:30", "F7",       GRAY,   BLACK, 0 },

  // 파란색 배경 + 하얀색 글자
  { "KEY:13", "IGNITING", BLUE,   WHITE, 0 },
  { "KEY:8",  "PRCTRL",   BLUE,   WHITE, 0 },
  { "KEY:43", "THC",      BLUE,   WHITE, 0 },
  { "KEY:38", "CUTTING",  BLUE,   WHITE, 0 },
  { "KEY:14", "PREHEA",   BLUE,   WHITE, 0 },

  // 빨간색 배경 + 하얀색 글자
  { "KEY:9",  "CLOSE",    RED,    WHITE, 0 },

  // 반시계 원형 화살표 + 중앙 문자
  { "KEY:35", "I",        GREEN,  WHITE, 5 },
  { "KEY:4",  "0",        RED,    WHITE, 5 }
};

const size_t SINGLE_KEY_COUNT =
  sizeof(SINGLE_KEYS) / sizeof(SINGLE_KEYS[0]);

// =========================
// KAIST LOGO
// =========================

const int LOGO_WIDTH = 104;
const int LOGO_HEIGHT = 30;

const uint8_t KAIST_LOGO[] = {
  0x00, 0x1F, 0x00, 0xF8, 0x1F, 0x80, 0x3C, 0x07, 0xFF, 0x9F, 0xFF, 0xF0, 0x00,
  0x00, 0x1F, 0x01, 0xF0, 0x3F, 0x80, 0x7C, 0x0F, 0xFF, 0x9F, 0xFF, 0xF8, 0x00,
  0x00, 0x1F, 0x03, 0xF0, 0x3F, 0xC0, 0x7C, 0x1F, 0xFF, 0x9F, 0xFF, 0xF8, 0x00,
  0x00, 0x1F, 0x07, 0xE0, 0x7F, 0xC0, 0x7C, 0x3F, 0xFF, 0x9F, 0xFF, 0xF0, 0x00,
  0x00, 0x1F, 0x0F, 0xC0, 0x7F, 0xC0, 0x7C, 0x3E, 0x00, 0x00, 0x7C, 0x00, 0x00,
  0x00, 0x1F, 0x1F, 0x80, 0xFF, 0xE0, 0x7C, 0x3E, 0x00, 0x00, 0x7C, 0x00, 0x00,
  0x00, 0x1F, 0x3F, 0x00, 0xFB, 0xE0, 0x7C, 0x3E, 0x00, 0x00, 0x7C, 0x00, 0x00,
  0x00, 0x1F, 0x7E, 0x00, 0xF9, 0xF0, 0x7C, 0x3F, 0xFC, 0x00, 0x7C, 0x00, 0x00,
  0x00, 0x1F, 0xFC, 0x01, 0xF1, 0xF0, 0x7C, 0x3F, 0xFF, 0x80, 0x7C, 0x00, 0x00,
  0x00, 0x1F, 0xFC, 0x01, 0xF1, 0xF0, 0x7C, 0x1F, 0xFF, 0xC0, 0x7C, 0x00, 0x00,
  0x00, 0x1F, 0xFE, 0x03, 0xE0, 0xF8, 0x7C, 0x07, 0xFF, 0xC0, 0x7C, 0x00, 0x00,
  0x00, 0x1F, 0x3E, 0x03, 0xE0, 0xF8, 0x7C, 0x00, 0x07, 0xE0, 0x7C, 0x00, 0x00,
  0x00, 0x1F, 0x1F, 0x03, 0xE0, 0x7C, 0x7C, 0x00, 0x03, 0xE0, 0x7C, 0x00, 0x00,
  0x00, 0x1F, 0x0F, 0x87, 0xC0, 0x7C, 0x7C, 0x00, 0x03, 0xE0, 0x7C, 0x00, 0x00,
  0x00, 0x1F, 0x0F, 0xC7, 0xC0, 0x7E, 0x7C, 0x00, 0x07, 0xE0, 0x7C, 0x00, 0x00,
  0x00, 0x1F, 0x07, 0xEF, 0x9F, 0xFE, 0x7C, 0x3F, 0xFF, 0xC0, 0x7C, 0x00, 0x00,
  0x00, 0x1F, 0x03, 0xFF, 0x8F, 0xFE, 0x7C, 0x3F, 0xFF, 0xC0, 0x7C, 0x00, 0x00,
  0x00, 0x1F, 0x01, 0xFF, 0x0F, 0xFF, 0x7C, 0x3F, 0xFF, 0x00, 0x7C, 0x00, 0x00,
  0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
  0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
  0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
  0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
  0x00, 0x00, 0x00, 0x00, 0x00, 0x17, 0xFF, 0xE8, 0x00, 0x00, 0x00, 0x00, 0x00,
  0x00, 0x00, 0x01, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00, 0x00, 0x00,
  0x00, 0x07, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xE0, 0x00,
  0x0F, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xF0,
  0x1F, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xF8,
  0x00, 0x1F, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xF8, 0x00,
  0x00, 0x00, 0x07, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xE0, 0x00, 0x00,
  0x00, 0x00, 0x00, 0x00, 0x07, 0xFF, 0xFF, 0xFF, 0xE0, 0x00, 0x00, 0x00, 0x00
};

// =========================
// DRAW LOGO
// 어두운 배경에서는 흰색 로고
// =========================

void drawLogo(bool whiteLogo) {
  const int startX = 18;
  const int startY = 16;
  const int bytesPerRow = (LOGO_WIDTH + 7) / 8;

  for (int y = 0; y < LOGO_HEIGHT; y++) {
    uint16_t color = whiteLogo
      ? WHITE
      : (y < 20 ? KAIST_BLUE : KAIST_CYAN);

    for (int x = 0; x < LOGO_WIDTH; x++) {
      uint8_t bits =
        KAIST_LOGO[y * bytesPerRow + x / 8];

      if (bits & (0x80 >> (x % 8))) {
        gfx->drawPixel(startX + x, startY + y, color);
      }
    }
  }
}

// =========================
// CENTER TEXT
// =========================

void drawCenteredText(
  const char *text,
  int centerX,
  int centerY,
  int maxWidth,
  int maxHeight,
  int maxSize,
  uint16_t color
) {
  int16_t x1, y1;
  uint16_t textWidth, textHeight;

  gfx->setTextWrap(false);
  gfx->setTextColor(color);

  int size = maxSize;

  for (; size > 1; size--) {
    gfx->setTextSize(size);

    gfx->getTextBounds(
      text, 0, 0,
      &x1, &y1,
      &textWidth, &textHeight
    );

    if (textWidth <= maxWidth &&
        textHeight <= maxHeight) {
      break;
    }
  }

  gfx->setTextSize(size);

  gfx->getTextBounds(
    text, 0, 0,
    &x1, &y1,
    &textWidth, &textHeight
  );

  gfx->setCursor(
    centerX - (int)textWidth / 2 - x1,
    centerY - (int)textHeight / 2 - y1
  );

  gfx->print(text);
}

// =========================
// SPLIT SCREEN
// =========================

void showSplitScreen(
  const char *leftText,
  const char *rightText
) {
  const int w = gfx->width();
  const int h = gfx->height();

  gfx->fillScreen(WHITE);

  gfx->fillTriangle(
    0, h - 1,
    w - 1, 0,
    w - 1, h - 1,
    GRAY
  );

  for (int offset = -2; offset <= 2; offset++) {
    gfx->drawLine(
      0, h - 1 + offset,
      w - 1, offset,
      BLACK
    );
  }

  drawLogo(false);

  drawCenteredText(
    leftText,
    w * 23 / 100,
    h * 41 / 100,
    w * 30 / 100,
    h * 40 / 100,
    20,
    BLACK
  );

  drawCenteredText(
    rightText,
    w * 76 / 100,
    h * 65 / 100,
    w * 30 / 100,
    h * 40 / 100,
    20,
    BLACK
  );
}

// =========================
// DIRECTION ARROW
// =========================

void drawArrow(uint8_t direction, uint16_t color) {
  const int w = gfx->width();
  const int h = gfx->height();

  const int cx = w / 2;
  const int cy = h * 57 / 100;
  const int base = (w < h) ? w : h;

  const int length = base * 56 / 100;
  const int half = length / 2;
  const int head = length * 42 / 100;
  const int wing = length * 30 / 100;
  const int shaft = length * 18 / 100;

  if (direction == 1) {
    // 위
    gfx->fillRect(
      cx - shaft / 2, cy - half + head,
      shaft, length - head + 1, color
    );

    gfx->fillTriangle(
      cx, cy - half,
      cx - wing, cy - half + head,
      cx + wing, cy - half + head,
      color
    );
  }
  else if (direction == 2) {
    // 왼쪽
    gfx->fillRect(
      cx - half + head, cy - shaft / 2,
      length - head + 1, shaft, color
    );

    gfx->fillTriangle(
      cx - half, cy,
      cx - half + head, cy - wing,
      cx - half + head, cy + wing,
      color
    );
  }
  else if (direction == 3) {
    // 아래
    gfx->fillRect(
      cx - shaft / 2, cy - half,
      shaft, length - head + 1, color
    );

    gfx->fillTriangle(
      cx, cy + half,
      cx - wing, cy + half - head,
      cx + wing, cy + half - head,
      color
    );
  }
  else if (direction == 4) {
    // 오른쪽
    gfx->fillRect(
      cx - half, cy - shaft / 2,
      length - head + 1, shaft, color
    );

    gfx->fillTriangle(
      cx + half, cy,
      cx + half - head, cy - wing,
      cx + half - head, cy + wing,
      color
    );
  }
}

// =========================
// COUNTERCLOCKWISE ARROW
// 반시계 방향 원형 테두리 + 중앙 문자
// =========================

void drawCounterclockwise(
  const char *text,
  uint16_t color
) {
  const int w = gfx->width();
  const int h = gfx->height();

  const int cx = w / 2;
  const int cy = h * 57 / 100;
  const int base = (w < h) ? w : h;

  const int radius = base * 29 / 100;
  const int thickness = base * 3 / 100;
  const float radians = 0.01745329252f;

  // 화면 좌표에서 y를 빼므로,
  // 각도가 커질수록 반시계 방향으로 진행.
  const int startAngle = 30;
  const int endAngle = 330;

  // 굵은 원호
  for (int r = radius - thickness / 2;
       r <= radius + thickness / 2;
       r++) {

    for (int angle = startAngle;
         angle < endAngle;
         angle++) {

      float a1 = angle * radians;
      float a2 = (angle + 1) * radians;

      int x1 = (int)lroundf(cx + r * cosf(a1));
      int y1 = (int)lroundf(cy - r * sinf(a1));
      int x2 = (int)lroundf(cx + r * cosf(a2));
      int y2 = (int)lroundf(cy - r * sinf(a2));

      gfx->drawLine(x1, y1, x2, y2, color);
    }
  }

  // 원호 끝의 반시계 방향 접선
  const float end = endAngle * radians;

  const float ex = cx + radius * cosf(end);
  const float ey = cy - radius * sinf(end);

  const float tx = -sinf(end);
  const float ty = -cosf(end);

  // 접선에 수직인 방향
  const float nx = -ty;
  const float ny = tx;

  const float headLength = base * 0.10f;
  const float headWidth = base * 0.055f;

  // 화살촉 꼭짓점
  const int tipX = (int)lroundf(
    ex + tx * headLength * 0.55f
  );
  const int tipY = (int)lroundf(
    ey + ty * headLength * 0.55f
  );

  // 화살촉 밑변 중심
  const float backX =
    ex - tx * headLength * 0.45f;
  const float backY =
    ey - ty * headLength * 0.45f;

  gfx->fillTriangle(
    tipX,
    tipY,
    (int)lroundf(backX + nx * headWidth),
    (int)lroundf(backY + ny * headWidth),
    (int)lroundf(backX - nx * headWidth),
    (int)lroundf(backY - ny * headWidth),
    color
  );

  drawCenteredText(
    text,
    cx,
    cy,
    radius,
    radius,
    16,
    color
  );
}

// =========================
// SINGLE COLOR SCREEN
// =========================

void showSingleScreen(
  const char *text,
  uint16_t background,
  uint16_t foreground,
  uint8_t symbol
) {
  const int w = gfx->width();
  const int h = gfx->height();

  gfx->fillScreen(background);

  // 파랑/빨강/초록 화면에서는 로고도 흰색
  drawLogo(foreground == WHITE);

  if (symbol == 5) {
    drawCounterclockwise(text, foreground);
  }
  else if (symbol >= 1 && symbol <= 4) {
    drawArrow(symbol, foreground);
  }
  else {
    drawCenteredText(
      text,
      w / 2,
      h * 57 / 100,
      w - 36,
      h * 65 / 100,
      28,
      foreground
    );
  }
}

// =========================
// NORMAL / STATUS SCREEN
// =========================

void showNormalScreen(
  const char *message,
  bool large
) {
  const int w = gfx->width();
  const int h = gfx->height();

  gfx->fillScreen(WHITE);
  drawLogo(false);

  if (strlen(message) > 30) {
    gfx->setTextColor(BLACK);
    gfx->setTextSize(2);
    gfx->setTextWrap(true);
    gfx->setCursor(18, 90);
    gfx->print(message);
    gfx->setTextWrap(false);
    return;
  }

  drawCenteredText(
    message,
    w / 2,
    h * 57 / 100,
    w - 36,
    h / 2,
    large ? 16 : 3,
    BLACK
  );
}

// =========================
// HANDLE MESSAGE
// =========================

void handleMessage(const char *message) {
  Serial.print("RX: ");
  Serial.println(message);

  if (strcmp(message, "PING") == 0) {
    peer.println("PONG");
    return;
  }

  if (strcmp(message, "PONG") == 0) {
    return;
  }

  if (strncmp(message, "ACK:", 4) == 0 ||
      strncmp(message, "ERR:", 4) == 0) {
    return;
  }

  mirrorKeyToBle(message);

  bool matched = false;

  // 분할 화면
  for (size_t i = 0; i < SPLIT_KEY_COUNT; i++) {
    if (strcmp(message, SPLIT_KEYS[i].command) == 0) {
      showSplitScreen(
        SPLIT_KEYS[i].left,
        SPLIT_KEYS[i].right
      );

      matched = true;
      break;
    }
  }

  // 단색 화면
  if (!matched) {
    for (size_t i = 0; i < SINGLE_KEY_COUNT; i++) {
      if (strcmp(message, SINGLE_KEYS[i].command) == 0) {
        showSingleScreen(
          SINGLE_KEYS[i].text,
          SINGLE_KEYS[i].background,
          SINGLE_KEYS[i].foreground,
          SINGLE_KEYS[i].symbol
        );

        matched = true;
        break;
      }
    }
  }

  // 아직 지정하지 않은 키
  if (!matched) {
    showNormalScreen(message, true);
  }

  peer.print("ACK:");
  peer.println(message);
}

// =========================
// SETUP
// =========================

void setup() {
  Serial.begin(115200);

  gfx->begin();
  gfx->setTextWrap(false);

  showNormalScreen("STARTING WIFI", false);

  if (WiFi.status() == WL_NO_MODULE) {
    showNormalScreen("WIFI ERROR", false);

    while (true) {
      delay(1000);
    }
  }

  WiFi.config(AP_IP);

  int status = WiFi.beginAP(
    WIFI_NAME,
    WIFI_PASSWORD
  );

  if (status != WL_AP_LISTENING) {
    showNormalScreen("AP FAILED", false);

    while (true) {
      delay(1000);
    }
  }

  delay(5000);
  server.begin();
  beginBleMirror();

  Serial.println("AP READY");
  Serial.println(WiFi.localIP());

  showNormalScreen("WAITING...", false);
}

// =========================
// LOOP
// =========================

void loop() {
  pollBleMirror();
  if (!peer || !peer.connected()) {
    peer.stop();

    linePos = 0;
    lineOverflow = false;

    WiFiClient newClient = server.available();

    if (newClient) {
      peer = newClient;

      Serial.println("LINK UP");
      showNormalScreen("READY", false);
    }

    return;
  }

  while (peer.available()) {
    int received = peer.read();

    if (received < 0) {
      break;
    }

    char c = (char)received;

    if (c == '\r') {
      continue;
    }

    if (c == '\n') {
      if (lineOverflow) {
        peer.println("ERR:line too long");
      }
      else if (linePos > 0) {
        lineBuffer[linePos] = '\0';
        handleMessage(lineBuffer);
      }

      linePos = 0;
      lineOverflow = false;
    }
    else if (!lineOverflow) {
      if (linePos < (int)sizeof(lineBuffer) - 1) {
        lineBuffer[linePos++] = c;
      } else {
        lineOverflow = true;
      }
    }
  }
}