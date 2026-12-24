// LZHAM alpha predates standard C++ <stdint.h> constant macros. Keep the
// old names local to the decoder translation units without editing upstream.
#pragma once
#include <algorithm>
#include <limits>
#include <stdint.h>
#include <string.h>
#undef INT8_MIN
#undef INT8_MAX
#undef UINT8_MAX
#undef INT16_MIN
#undef INT16_MAX
#undef UINT16_MAX
#undef INT32_MIN
#undef INT32_MAX
#undef UINT32_MAX
#undef INT64_MIN
#undef INT64_MAX
#undef UINT64_MAX
