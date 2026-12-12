/* DESK helper for GATE-SEP (#347): 77 payload bits -> message text with the vendored ft8_lib unpacker (MIT), the same message.c the product DLL is built from.
 * Not product code. No callsign hash table: a hashed call renders as <...>, as an unresolved one does in the daemon. */
#include <string.h>
#include "ft8/message.h"

/* The product defines this in ft8_shim.c (see stpcpy_msvc_compat.h); this standalone helper needs its own. */
char* stpcpy(char* dest, const char* src)
{
    while ((*dest = *src++) != '\0') dest++;
    return dest;
}

__declspec(dllexport) int desk_unpack(const unsigned char* payload10, char* out, int cap)
{
    ftx_message_t m;
    char text[FTX_MAX_MESSAGE_LENGTH + 64];
    memset(&m, 0, sizeof(m));
    memcpy(m.payload, payload10, 10);
    memset(text, 0, sizeof(text));
    if (ftx_message_decode(&m, NULL, text) != FTX_MESSAGE_RC_OK) return -1;
    if ((int)strlen(text) >= cap) return -1;
    strcpy(out, text);
    return (int)strlen(out);
}
