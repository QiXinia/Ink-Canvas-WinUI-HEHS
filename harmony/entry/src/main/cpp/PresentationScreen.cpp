#include <chrono>
#include <cstdint>
#include <cstring>
#include <mutex>
#include <utility>
#include <vector>
#include <multimedia/player_framework/native_avbuffer.h>
#include <multimedia/player_framework/native_avscreen_capture.h>
#include <napi/native_api.h>
#include <native_buffer/native_buffer.h>

namespace {
using Clock = std::chrono::steady_clock;
constexpr int32_t kMaximumEdge = 1280;
constexpr auto kFrameSpacing = std::chrono::milliseconds(250);

struct CaptureSession {
    std::mutex gate;
    OH_AVScreenCapture* capture = nullptr;
    uintptr_t generation = 0;
    bool sourceSelected = false;
    bool started = false;
    bool ended = false;
    int32_t endCode = 0;
    Clock::time_point lastFrame {};
    std::vector<uint8_t> frame;
    int32_t width = 0;
    int32_t height = 0;
};

CaptureSession session;

bool IsCurrent(OH_AVScreenCapture* capture, void* context)
{
    return session.capture == capture && session.generation == reinterpret_cast<uintptr_t>(context);
}

void EndCapture(int32_t code)
{
    session.ended = true;
    session.endCode = code;
    session.frame.clear();
}

void ErrorCallback(OH_AVScreenCapture* capture, int32_t code, void* context)
{
    std::lock_guard<std::mutex> lock(session.gate);
    if (IsCurrent(capture, context)) EndCapture(code == 0 ? -1 : code);
}

void StateCallback(OH_AVScreenCapture* capture, OH_AVScreenCaptureStateCode code, void* context)
{
    std::lock_guard<std::mutex> lock(session.gate);
    if (!IsCurrent(capture, context) || session.ended) return;
    switch (code) {
        case OH_SCREEN_CAPTURE_STATE_STARTED:
            session.started = true;
            break;
        case OH_SCREEN_CAPTURE_STATE_CANCELED:
        case OH_SCREEN_CAPTURE_STATE_STOPPED_BY_USER:
        case OH_SCREEN_CAPTURE_STATE_INTERRUPTED_BY_OTHER:
        case OH_SCREEN_CAPTURE_STATE_STOPPED_BY_CALL:
        case OH_SCREEN_CAPTURE_STATE_ENTER_PRIVATE_SCENE:
        case OH_SCREEN_CAPTURE_STATE_STOPPED_BY_USER_SWITCHES:
        case OH_SCREEN_CAPTURE_STATE_PAUSED_BY_USER:
            EndCapture(static_cast<int32_t>(code));
            break;
        default:
            break;
    }
}

void SelectCallback(OH_AVScreenCapture* capture, OH_AVScreenCapture_UserSelectionInfo* selection, void* context)
{
    std::lock_guard<std::mutex> lock(session.gate);
    if (!IsCurrent(capture, context) || session.ended || selection == nullptr) return;
    if (session.sourceSelected) EndCapture(OH_SCREEN_CAPTURE_STATE_STOPPED_BY_USER_SWITCHES);
    else session.sourceSelected = true;
}

void PrivacyCallback(OH_AVScreenCapture* capture, OH_PrivacyProtectInfo* privacy, void* context)
{
    std::lock_guard<std::mutex> lock(session.gate);
    if (IsCurrent(capture, context) && privacy != nullptr &&
        (privacy->systemWindowProtection || privacy->sensitiveAppProtection)) {
        EndCapture(OH_SCREEN_CAPTURE_STATE_ENTER_PRIVATE_SCENE);
    }
}

void CopyBuffer(OH_AVScreenCapture* capture, OH_AVBuffer* data, OH_AVScreenCaptureBufferType type,
    int64_t, void* context)
{
    if (data == nullptr || type != OH_SCREEN_CAPTURE_BUFFERTYPE_VIDEO) return;
    std::lock_guard<std::mutex> lock(session.gate);
    const auto now = Clock::now();
    if (!IsCurrent(capture, context) || !session.started || !session.sourceSelected || session.ended ||
        now - session.lastFrame < kFrameSpacing) return;

    OH_NativeBuffer* buffer = OH_AVBuffer_GetNativeBuffer(data);
    if (buffer == nullptr) return;
    OH_NativeBuffer_Config config {};
    OH_NativeBuffer_GetConfig(buffer, &config);
    const bool rgba = config.format == NATIVEBUFFER_PIXEL_FMT_RGBA_8888;
    const bool bgra = config.format == NATIVEBUFFER_PIXEL_FMT_BGRA_8888;
    if ((!rgba && !bgra) || config.width < 2 || config.height < 2 || config.width > kMaximumEdge ||
        config.height > kMaximumEdge || config.stride < config.width * 4) {
        OH_NativeBuffer_Unreference(buffer);
        return;
    }
    void* memory = nullptr;
    if (OH_NativeBuffer_Map(buffer, &memory) != 0) {
        OH_NativeBuffer_Unreference(buffer);
        return;
    }
    if (memory != nullptr) {
        const auto* pixels = static_cast<const uint8_t*>(memory);
        const size_t rowBytes = static_cast<size_t>(config.width) * 4;
        session.frame.resize(rowBytes * static_cast<size_t>(config.height));
        for (int32_t row = 0; row < config.height; ++row) {
            const auto* source = pixels + static_cast<size_t>(row) * config.stride;
            auto* target = session.frame.data() + static_cast<size_t>(row) * rowBytes;
            std::memcpy(target, source, rowBytes);
            if (bgra) {
                for (size_t i = 0; i < rowBytes; i += 4) std::swap(target[i], target[i + 2]);
            }
        }
        session.width = config.width;
        session.height = config.height;
        session.lastFrame = now;
    }
    OH_NativeBuffer_Unmap(buffer);
    OH_NativeBuffer_Unreference(buffer);
}

void StopCapture()
{
    OH_AVScreenCapture* previous;
    {
        std::lock_guard<std::mutex> lock(session.gate);
        ++session.generation;
        previous = std::exchange(session.capture, nullptr);
        session.frame.clear();
        session.sourceSelected = false;
        session.started = false;
        session.ended = false;
        session.endCode = 0;
        session.lastFrame = {};
    }
    if (previous != nullptr) {
        OH_AVScreenCapture_StopScreenCapture(previous);
        OH_AVScreenCapture_Release(previous);
    }
}

int32_t StartCapture(int32_t width, int32_t height)
{
    StopCapture();
    if (width < 2 || height < 2 || width > kMaximumEdge || height > kMaximumEdge) return -1;
    OH_AVScreenCapture* capture = OH_AVScreenCapture_Create();
    if (capture == nullptr) return -1;
    void* context;
    {
        std::lock_guard<std::mutex> lock(session.gate);
        session.capture = capture;
        context = reinterpret_cast<void*>(session.generation);
    }
    OH_AVScreenCaptureConfig config {};
    config.captureMode = OH_CAPTURE_HOME_SCREEN;
    config.dataType = OH_ORIGINAL_STREAM;
    config.videoInfo.videoCapInfo.videoFrameWidth = width;
    config.videoInfo.videoCapInfo.videoFrameHeight = height;
    config.videoInfo.videoCapInfo.videoSource = OH_VIDEO_SOURCE_SURFACE_RGBA;
    auto result = OH_AVScreenCapture_Init(capture, config);
    OH_AVScreenCapture_CaptureStrategy* strategy = nullptr;
    if (result == AV_SCREEN_CAPTURE_ERR_OK) {
        strategy = OH_AVScreenCapture_CreateCaptureStrategy();
        result = strategy == nullptr ? AV_SCREEN_CAPTURE_ERR_INVALID_VAL :
            OH_AVScreenCapture_StrategyForPickerPopUp(strategy, true);
    }
    if (result == AV_SCREEN_CAPTURE_ERR_OK) result = OH_AVScreenCapture_SetCaptureStrategy(capture, strategy);
    if (strategy != nullptr) OH_AVScreenCapture_ReleaseCaptureStrategy(strategy);
    if (result == AV_SCREEN_CAPTURE_ERR_OK) result = OH_AVScreenCapture_SetSelectionCallback(capture, SelectCallback, context);
    if (result == AV_SCREEN_CAPTURE_ERR_OK) result = OH_AVScreenCapture_SetPrivacyProtectCallback(capture, PrivacyCallback, context);
    if (result == AV_SCREEN_CAPTURE_ERR_OK) result = OH_AVScreenCapture_SetStateCallback(capture, StateCallback, context);
    if (result == AV_SCREEN_CAPTURE_ERR_OK) result = OH_AVScreenCapture_SetErrorCallback(capture, ErrorCallback, context);
    if (result == AV_SCREEN_CAPTURE_ERR_OK) result = OH_AVScreenCapture_SetDataCallback(capture, CopyBuffer, context);
    if (result == AV_SCREEN_CAPTURE_ERR_OK) {
        OH_AVScreenCapture_SetPickerMode(capture, OH_CAPTURE_PICKER_MODE_SCREEN_AND_WINDOW);
        OH_AVScreenCapture_SetMicrophoneEnabled(capture, false);
        OH_AVScreenCapture_SetMaxVideoFrameRate(capture, 4);
        result = OH_AVScreenCapture_StartScreenCapture(capture);
    }
    if (result != AV_SCREEN_CAPTURE_ERR_OK) StopCapture();
    return static_cast<int32_t>(result);
}

napi_value Number(napi_env env, int32_t number)
{
    napi_value value = nullptr;
    napi_create_int32(env, number, &value);
    return value;
}

napi_value Start(napi_env env, napi_callback_info info)
{
    size_t length = 2;
    napi_value args[2] {};
    int32_t width = 0;
    int32_t height = 0;
    if (napi_get_cb_info(env, info, &length, args, nullptr, nullptr) != napi_ok || length != 2 ||
        napi_get_value_int32(env, args[0], &width) != napi_ok || napi_get_value_int32(env, args[1], &height) != napi_ok) {
        return Number(env, -1);
    }
    return Number(env, StartCapture(width, height));
}

napi_value Stop(napi_env env, napi_callback_info)
{
    StopCapture();
    napi_value value;
    napi_get_undefined(env, &value);
    return value;
}

napi_value Status(napi_env env, napi_callback_info)
{
    std::lock_guard<std::mutex> lock(session.gate);
    return Number(env, session.ended ? session.endCode : 0);
}

napi_value Poll(napi_env env, napi_callback_info)
{
    std::vector<uint8_t> frame;
    int32_t width = 0;
    int32_t height = 0;
    {
        std::lock_guard<std::mutex> lock(session.gate);
        if (!session.frame.empty() && !session.ended) {
            frame.swap(session.frame);
            width = session.width;
            height = session.height;
        }
    }
    if (frame.empty()) {
        napi_value value;
        napi_get_null(env, &value);
        return value;
    }
    napi_value object;
    napi_value pixels;
    void* data = nullptr;
    if (napi_create_object(env, &object) != napi_ok ||
        napi_create_arraybuffer(env, frame.size(), &data, &pixels) != napi_ok || data == nullptr) return nullptr;
    std::memcpy(data, frame.data(), frame.size());
    napi_set_named_property(env, object, "width", Number(env, width));
    napi_set_named_property(env, object, "height", Number(env, height));
    napi_set_named_property(env, object, "rgba", pixels);
    return object;
}

napi_value Initialize(napi_env env, napi_value exports)
{
    napi_property_descriptor properties[] = {
        {"start", nullptr, Start, nullptr, nullptr, nullptr, napi_default, nullptr},
        {"stop", nullptr, Stop, nullptr, nullptr, nullptr, napi_default, nullptr},
        {"status", nullptr, Status, nullptr, nullptr, nullptr, napi_default, nullptr},
        {"poll", nullptr, Poll, nullptr, nullptr, nullptr, napi_default, nullptr}
    };
    napi_define_properties(env, exports, sizeof(properties) / sizeof(properties[0]), properties);
    return exports;
}

napi_module module = {1, 0, nullptr, Initialize, "inkcanvas_presentation", nullptr, {nullptr}};
} // namespace

extern "C" __attribute__((constructor)) void RegisterInkCanvasPresentation()
{
    napi_module_register(&module);
}
