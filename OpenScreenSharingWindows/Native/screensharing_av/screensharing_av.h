#ifndef SCREENSHARING_AV_H
#define SCREENSHARING_AV_H

#include <stdint.h>

#define SSAV_API __declspec(dllexport)

enum {
    SSAV_OK = 0,
    SSAV_NEED_MORE_DATA = 1,

    SSAV_ERR_INVALID_ARGUMENT = -1,
    SSAV_ERR_OUT_OF_MEMORY = -2,
    SSAV_ERR_CODEC_UNSUPPORTED = -3,
    SSAV_ERR_DECODE_FAILED = -4,
    SSAV_ERR_BUFFER_TOO_SMALL = -5,
    SSAV_ERR_HARDWARE_UNAVAILABLE = -6,
};

enum {
    SSAV_CODEC_HEVC = 1,
    SSAV_CODEC_H264 = 2,
};

typedef struct SSAVVideoDecoder SSAVVideoDecoder;
typedef struct SSAVAudioDecoder SSAVAudioDecoder;

typedef struct SSAVVideoFrame {
    void *d3d11_texture;
    uint32_t d3d11_subresource;
    uint32_t dxgi_format;
    const uint8_t *planes[3];
    int32_t strides[3];
    int32_t plane_count;
    int32_t width;
    int32_t height;
    int32_t texture_width;
    int32_t texture_height;
    int32_t bit_depth;
    int32_t chroma_shift_x;
    int32_t chroma_shift_y;
    int32_t av_color_range;
    int32_t av_color_primaries;
    int32_t av_color_trc;
    int32_t av_colorspace;
} SSAVVideoFrame;

typedef struct SSAVNV12Picture {
    const uint8_t *luma;
    const uint8_t *chroma;
    int32_t luma_stride;
    int32_t chroma_stride;
    int32_t width;
    int32_t height;
} SSAVNV12Picture;

SSAV_API int32_t ssav_video_decoder_create(
    int32_t codec,
    void *d3d11_device,
    int32_t require_hardware,
    const uint8_t *length_prefixed_parameter_sets,
    int32_t parameter_sets_size,
    SSAVVideoDecoder **out_decoder
);

SSAV_API int32_t ssav_video_decoder_decode(
    SSAVVideoDecoder *decoder,
    const uint8_t *length_prefixed_nal_units,
    int32_t size,
    SSAVVideoFrame *out_frame
);

SSAV_API int32_t ssav_video_decoder_decode_nv12(
    SSAVVideoDecoder *decoder,
    const uint8_t *length_prefixed_nal_units,
    int32_t size,
    SSAVNV12Picture *out_picture
);

SSAV_API void ssav_video_decoder_destroy(SSAVVideoDecoder *decoder);

SSAV_API int32_t ssav_audio_decoder_create(
    int32_t sample_rate,
    int32_t channels,
    const uint8_t *magic_cookie,
    int32_t magic_cookie_size,
    SSAVAudioDecoder **out_decoder
);

SSAV_API int32_t ssav_audio_decoder_decode(
    SSAVAudioDecoder *decoder,
    const uint8_t *data,
    int32_t size,
    float *out_interleaved_samples,
    int32_t max_frames,
    int32_t *out_frames
);

SSAV_API void ssav_audio_decoder_destroy(SSAVAudioDecoder *decoder);

#endif
