#ifndef INERTIA_EMBEDDED_CONSOLE_H
#define INERTIA_EMBEDDED_CONSOLE_H

#include <stddef.h>
#include <stdint.h>
#include <string.h>

// A render can collect up to 16 messages and 2048 UTF-8 bytes including framing.
// Each record is a level byte, two little-endian length bytes and the message.
typedef struct {
    uint8_t bytes[2048];
    size_t length;
    size_t start;
    unsigned int count;
    int enabled;
} inertia_console;

static inline void inertia_console_reset(inertia_console *console) {
    console->length = 0;
    console->count = 0;
}

static inline int inertia_console_begin(inertia_console *console, uint8_t level) {
    if (!console->enabled || console->count >= 16 || sizeof console->bytes - console->length <= 3) return 0;
    console->start = console->length;
    console->bytes[console->length] = level;
    console->length += 3;
    console->count++;
    return 1;
}

static inline void inertia_console_append(inertia_console *console, const char *value, size_t length) {
    size_t room = sizeof console->bytes - console->length;
    size_t message_room = 512 - (console->length - console->start - 3);
    if (room > message_room) room = message_room;
    if (length > room) length = room;
    memcpy(console->bytes + console->length, value, length);
    console->length += length;
}

static inline void inertia_console_end(inertia_console *console) {
    size_t length = console->length - console->start - 3;
    console->bytes[console->start + 1] = (uint8_t)length;
    console->bytes[console->start + 2] = (uint8_t)(length >> 8);
}

#endif
