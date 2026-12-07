#define COBJMACROS
#define WIN32_LEAN_AND_MEAN
#ifndef _WIN32_WINNT
#define _WIN32_WINNT 0x0A00
#endif

#include "screensharing_av.h"

#include <errno.h>
#include <limits.h>
#include <stdlib.h>
#include <string.h>

#include <windows.h>
#include <d3d11.h>

#include <libavcodec/avcodec.h>
#include <libavutil/buffer.h>
#include <libavutil/channel_layout.h>
#include <libavutil/common.h>
#include <libavutil/cpu.h>
#include <libavutil/error.h>
#include <libavutil/frame.h>
#include <libavutil/hwcontext.h>
#include <libavutil/hwcontext_d3d11va.h>
#include <libavutil/log.h>
#include <libavutil/mem.h>
#include <libavutil/pixdesc.h>
#include <libavutil/pixfmt.h>
#include <libavutil/samplefmt.h>

struct SSAVVideoDecoder {
    int32_t codec;
    uint8_t *extradata;
    int32_t extradata_size;
    AVCodecContext *codec_ctx;
    AVFrame *frame;
    AVPacket *pkt;
    AVBufferRef *pkt_buf;
    int32_t pkt_buf_cap;
    AVBufferRef *hw_device_ctx;
    int require_hardware;
    int hardware_unavailable;
    int force_software;
    int decoded_any_frame;
    uint8_t *nv12_chroma;
    int32_t nv12_chroma_cap;
};

struct SSAVAudioDecoder {
    int32_t channels;
    AVCodecContext *codec_ctx;
    AVFrame *frame;
    AVPacket *pkt;
    AVBufferRef *pkt_buf;
    int32_t pkt_buf_cap;
};

static uint32_t read_be32(const uint8_t *p) {
    return ((uint32_t)p[0] << 24) |
           ((uint32_t)p[1] << 16) |
           ((uint32_t)p[2] << 8) |
           (uint32_t)p[3];
}

static int32_t write_annexb(uint8_t *dst, const uint8_t *src, int32_t size) {
    int32_t pos = 0;
    while (pos < size) {
        if (size - pos < 4) {
            return SSAV_ERR_INVALID_ARGUMENT;
        }
        uint32_t nal_size = read_be32(src + pos);
        if (nal_size == 0 || nal_size > (uint32_t)(size - pos - 4)) {
            return SSAV_ERR_INVALID_ARGUMENT;
        }
        dst[pos] = 0;
        dst[pos + 1] = 0;
        dst[pos + 2] = 0;
        dst[pos + 3] = 1;
        memcpy(dst + pos + 4, src + pos + 4, nal_size);
        pos += 4 + (int32_t)nal_size;
    }
    return SSAV_OK;
}

static int32_t ensure_packet_buffer(AVBufferRef **pkt_buf, int32_t *pkt_buf_cap, int32_t size) {
    if (size <= 0 || size > INT32_MAX - AV_INPUT_BUFFER_PADDING_SIZE) {
        return SSAV_ERR_INVALID_ARGUMENT;
    }
    int32_t needed = size + AV_INPUT_BUFFER_PADDING_SIZE;
    if (*pkt_buf == NULL || !av_buffer_is_writable(*pkt_buf) || *pkt_buf_cap < needed) {
        int32_t alloc_cap = needed;
        if (*pkt_buf_cap > 0 && *pkt_buf_cap <= INT32_MAX / 2 && *pkt_buf_cap * 2 > alloc_cap) {
            alloc_cap = *pkt_buf_cap * 2;
        }
        av_buffer_unref(pkt_buf);
        *pkt_buf_cap = 0;
        *pkt_buf = av_buffer_alloc((size_t)alloc_cap);
        if (*pkt_buf == NULL) {
            return SSAV_ERR_OUT_OF_MEMORY;
        }
        *pkt_buf_cap = alloc_cap;
    }
    memset((*pkt_buf)->data + size, 0, AV_INPUT_BUFFER_PADDING_SIZE);
    return SSAV_OK;
}

static int attach_packet(AVPacket *pkt, AVBufferRef *pkt_buf, int32_t size) {
    pkt->buf = av_buffer_ref(pkt_buf);
    if (pkt->buf == NULL) {
        return 0;
    }
    pkt->data = pkt_buf->data;
    pkt->size = size;
    return 1;
}

static enum AVPixelFormat select_pixel_format(AVCodecContext *ctx, const enum AVPixelFormat *pix_fmts) {
    SSAVVideoDecoder *dec = (SSAVVideoDecoder *)ctx->opaque;
    if (dec->hw_device_ctx != NULL && !dec->force_software) {
        for (const enum AVPixelFormat *p = pix_fmts; *p != AV_PIX_FMT_NONE; p++) {
            if (*p == AV_PIX_FMT_D3D11) {
                return AV_PIX_FMT_D3D11;
            }
        }
    }
    if (dec->require_hardware) {
        dec->hardware_unavailable = 1;
        return AV_PIX_FMT_NONE;
    }
    for (const enum AVPixelFormat *p = pix_fmts; *p != AV_PIX_FMT_NONE; p++) {
        const AVPixFmtDescriptor *desc = av_pix_fmt_desc_get(*p);
        if (desc != NULL && (desc->flags & AV_PIX_FMT_FLAG_HWACCEL) == 0) {
            return *p;
        }
    }
    return AV_PIX_FMT_NONE;
}

static int32_t open_video_codec_context(SSAVVideoDecoder *dec) {
    const AVCodec *codec = avcodec_find_decoder(dec->codec == SSAV_CODEC_HEVC ? AV_CODEC_ID_HEVC : AV_CODEC_ID_H264);
    if (codec == NULL) {
        return SSAV_ERR_CODEC_UNSUPPORTED;
    }

    AVCodecContext *ctx = avcodec_alloc_context3(codec);
    if (ctx == NULL) {
        return SSAV_ERR_OUT_OF_MEMORY;
    }

    ctx->opaque = dec;
    ctx->flags |= AV_CODEC_FLAG_LOW_DELAY;
    ctx->thread_type = FF_THREAD_SLICE;
    ctx->thread_count = FFMIN(av_cpu_count(), 8);
    ctx->get_format = select_pixel_format;

    if (dec->extradata != NULL) {
        ctx->extradata = (uint8_t *)av_mallocz((size_t)dec->extradata_size + AV_INPUT_BUFFER_PADDING_SIZE);
        if (ctx->extradata == NULL) {
            avcodec_free_context(&ctx);
            return SSAV_ERR_OUT_OF_MEMORY;
        }
        memcpy(ctx->extradata, dec->extradata, (size_t)dec->extradata_size);
        ctx->extradata_size = dec->extradata_size;
    }

    if (dec->hw_device_ctx != NULL && !dec->force_software) {
        ctx->hw_device_ctx = av_buffer_ref(dec->hw_device_ctx);
        if (ctx->hw_device_ctx == NULL) {
            avcodec_free_context(&ctx);
            return SSAV_ERR_OUT_OF_MEMORY;
        }
        ctx->extra_hw_frames = 2;
    }

    if (avcodec_open2(ctx, codec, NULL) < 0) {
        avcodec_free_context(&ctx);
        return SSAV_ERR_CODEC_UNSUPPORTED;
    }

    avcodec_free_context(&dec->codec_ctx);
    dec->codec_ctx = ctx;
    return SSAV_OK;
}

static void fill_frame_traits(const AVFrame *frame, const AVCodecContext *ctx, const AVPixFmtDescriptor *desc, SSAVVideoFrame *out_frame) {
    enum AVColorRange range = frame->color_range != AVCOL_RANGE_UNSPECIFIED ? frame->color_range : ctx->color_range;
    if (range == AVCOL_RANGE_UNSPECIFIED &&
        (frame->format == AV_PIX_FMT_YUVJ420P ||
         frame->format == AV_PIX_FMT_YUVJ422P ||
         frame->format == AV_PIX_FMT_YUVJ444P)) {
        range = AVCOL_RANGE_JPEG;
    }
    out_frame->width = frame->width;
    out_frame->height = frame->height;
    out_frame->bit_depth = desc->comp[0].depth;
    out_frame->chroma_shift_x = desc->log2_chroma_w;
    out_frame->chroma_shift_y = desc->log2_chroma_h;
    out_frame->av_color_range = (int32_t)range;
    out_frame->av_color_primaries = (int32_t)(frame->color_primaries != AVCOL_PRI_UNSPECIFIED ? frame->color_primaries : ctx->color_primaries);
    out_frame->av_color_trc = (int32_t)(frame->color_trc != AVCOL_TRC_UNSPECIFIED ? frame->color_trc : ctx->color_trc);
    out_frame->av_colorspace = (int32_t)(frame->colorspace != AVCOL_SPC_UNSPECIFIED ? frame->colorspace : ctx->colorspace);
}

static int32_t export_d3d11_frame(SSAVVideoDecoder *dec, SSAVVideoFrame *out_frame) {
    AVFrame *frame = dec->frame;
    const AVPixFmtDescriptor *sw_desc = av_pix_fmt_desc_get(dec->codec_ctx->sw_pix_fmt);
    if (sw_desc == NULL) {
        return SSAV_ERR_DECODE_FAILED;
    }
    ID3D11Texture2D *texture = (ID3D11Texture2D *)frame->data[0];
    D3D11_TEXTURE2D_DESC desc;
    ID3D11Texture2D_GetDesc(texture, &desc);

    memset(out_frame, 0, sizeof(*out_frame));
    out_frame->d3d11_texture = texture;
    out_frame->d3d11_subresource = (uint32_t)(intptr_t)frame->data[1];
    out_frame->dxgi_format = (uint32_t)desc.Format;
    out_frame->texture_width = (int32_t)desc.Width;
    out_frame->texture_height = (int32_t)desc.Height;
    fill_frame_traits(frame, dec->codec_ctx, sw_desc, out_frame);
    return SSAV_OK;
}

static int32_t export_software_frame(SSAVVideoDecoder *dec, SSAVVideoFrame *out_frame) {
    AVFrame *frame = dec->frame;
    const AVPixFmtDescriptor *desc = av_pix_fmt_desc_get((enum AVPixelFormat)frame->format);
    if (desc == NULL ||
        desc->nb_components != 3 ||
        (desc->flags & AV_PIX_FMT_FLAG_PLANAR) == 0 ||
        (desc->flags & (AV_PIX_FMT_FLAG_BE | AV_PIX_FMT_FLAG_RGB | AV_PIX_FMT_FLAG_PAL | AV_PIX_FMT_FLAG_HWACCEL)) != 0 ||
        av_pix_fmt_count_planes((enum AVPixelFormat)frame->format) != 3 ||
        desc->comp[0].depth > 16 ||
        desc->comp[0].step != (desc->comp[0].depth > 8 ? 2 : 1)) {
        return SSAV_ERR_DECODE_FAILED;
    }

    memset(out_frame, 0, sizeof(*out_frame));
    for (int i = 0; i < 3; i++) {
        out_frame->planes[i] = frame->data[i];
        out_frame->strides[i] = frame->linesize[i];
    }
    out_frame->plane_count = 3;
    out_frame->texture_width = frame->width;
    out_frame->texture_height = frame->height;
    fill_frame_traits(frame, dec->codec_ctx, desc, out_frame);
    return SSAV_OK;
}

SSAV_API int32_t ssav_video_decoder_create(
    int32_t codec,
    void *d3d11_device,
    int32_t require_hardware,
    const uint8_t *length_prefixed_parameter_sets,
    int32_t parameter_sets_size,
    SSAVVideoDecoder **out_decoder
) {
    if (out_decoder == NULL) {
        return SSAV_ERR_INVALID_ARGUMENT;
    }
    *out_decoder = NULL;
    if ((codec != SSAV_CODEC_HEVC && codec != SSAV_CODEC_H264) ||
        parameter_sets_size < 0 ||
        parameter_sets_size > INT32_MAX - AV_INPUT_BUFFER_PADDING_SIZE ||
        (parameter_sets_size > 0 && length_prefixed_parameter_sets == NULL)) {
        return SSAV_ERR_INVALID_ARGUMENT;
    }

    av_log_set_level(AV_LOG_QUIET);

    SSAVVideoDecoder *dec = (SSAVVideoDecoder *)calloc(1, sizeof(SSAVVideoDecoder));
    if (dec == NULL) {
        return SSAV_ERR_OUT_OF_MEMORY;
    }
    dec->codec = codec;
    dec->require_hardware = require_hardware != 0;
    dec->frame = av_frame_alloc();
    dec->pkt = av_packet_alloc();
    if (dec->frame == NULL || dec->pkt == NULL) {
        ssav_video_decoder_destroy(dec);
        return SSAV_ERR_OUT_OF_MEMORY;
    }

    int32_t status;
    if (parameter_sets_size > 0) {
        dec->extradata = (uint8_t *)av_mallocz((size_t)parameter_sets_size + AV_INPUT_BUFFER_PADDING_SIZE);
        if (dec->extradata == NULL) {
            ssav_video_decoder_destroy(dec);
            return SSAV_ERR_OUT_OF_MEMORY;
        }
        dec->extradata_size = parameter_sets_size;
        status = write_annexb(dec->extradata, length_prefixed_parameter_sets, parameter_sets_size);
        if (status != SSAV_OK) {
            ssav_video_decoder_destroy(dec);
            return status;
        }
    }

    if (d3d11_device != NULL) {
        AVBufferRef *hw_ref = av_hwdevice_ctx_alloc(AV_HWDEVICE_TYPE_D3D11VA);
        if (hw_ref != NULL) {
            AVD3D11VADeviceContext *d3d11_ctx = (AVD3D11VADeviceContext *)((AVHWDeviceContext *)hw_ref->data)->hwctx;
            ID3D11Device *device = (ID3D11Device *)d3d11_device;
            ID3D11Device_AddRef(device);
            d3d11_ctx->device = device;
            if (av_hwdevice_ctx_init(hw_ref) >= 0) {
                dec->hw_device_ctx = hw_ref;
            } else {
                av_buffer_unref(&hw_ref);
            }
        }
    }
    if (dec->require_hardware && dec->hw_device_ctx == NULL) {
        ssav_video_decoder_destroy(dec);
        return SSAV_ERR_HARDWARE_UNAVAILABLE;
    }

    status = open_video_codec_context(dec);
    if (status != SSAV_OK) {
        ssav_video_decoder_destroy(dec);
        return status;
    }

    *out_decoder = dec;
    return SSAV_OK;
}

static int32_t send_and_receive_video(SSAVVideoDecoder *dec, int32_t pkt_size) {
    if (!attach_packet(dec->pkt, dec->pkt_buf, pkt_size)) {
        return SSAV_ERR_OUT_OF_MEMORY;
    }

    av_frame_unref(dec->frame);
    int drained = 0;
    int ret = avcodec_send_packet(dec->codec_ctx, dec->pkt);
    if (ret == AVERROR(EAGAIN)) {
        ret = avcodec_receive_frame(dec->codec_ctx, dec->frame);
        if (ret >= 0) {
            drained = 1;
            ret = avcodec_send_packet(dec->codec_ctx, dec->pkt);
        }
    }
    av_packet_unref(dec->pkt);
    if (ret >= 0 && !drained) {
        ret = avcodec_receive_frame(dec->codec_ctx, dec->frame);
        if (ret == AVERROR(EAGAIN) || ret == AVERROR_EOF) {
            return dec->hardware_unavailable ? SSAV_ERR_HARDWARE_UNAVAILABLE : SSAV_NEED_MORE_DATA;
        }
    }
    if (ret < 0) {
        av_frame_unref(dec->frame);
        return dec->hardware_unavailable ? SSAV_ERR_HARDWARE_UNAVAILABLE : SSAV_ERR_DECODE_FAILED;
    }
    return SSAV_OK;
}

static int32_t decode_packet(SSAVVideoDecoder *dec, const uint8_t *data, int32_t size) {
    if (dec == NULL || data == NULL) {
        return SSAV_ERR_INVALID_ARGUMENT;
    }
    int32_t status = ensure_packet_buffer(&dec->pkt_buf, &dec->pkt_buf_cap, size);
    if (status != SSAV_OK) {
        return status;
    }
    status = write_annexb(dec->pkt_buf->data, data, size);
    if (status != SSAV_OK) {
        return status;
    }

    status = send_and_receive_video(dec, size);
    if (status == SSAV_ERR_DECODE_FAILED &&
        !dec->decoded_any_frame &&
        !dec->require_hardware &&
        dec->hw_device_ctx != NULL &&
        !dec->force_software) {
        dec->force_software = 1;
        status = open_video_codec_context(dec);
        if (status == SSAV_OK) {
            status = send_and_receive_video(dec, size);
        }
    }
    if (status == SSAV_OK) {
        dec->decoded_any_frame = 1;
    }
    return status;
}

SSAV_API int32_t ssav_video_decoder_decode(
    SSAVVideoDecoder *decoder,
    const uint8_t *length_prefixed_nal_units,
    int32_t size,
    SSAVVideoFrame *out_frame
) {
    if (out_frame == NULL) {
        return SSAV_ERR_INVALID_ARGUMENT;
    }
    int32_t status = decode_packet(decoder, length_prefixed_nal_units, size);
    if (status != SSAV_OK) {
        return status;
    }
    if (decoder->frame->format == AV_PIX_FMT_D3D11) {
        return export_d3d11_frame(decoder, out_frame);
    }
    return export_software_frame(decoder, out_frame);
}

SSAV_API int32_t ssav_video_decoder_decode_nv12(
    SSAVVideoDecoder *decoder,
    const uint8_t *length_prefixed_nal_units,
    int32_t size,
    SSAVNV12Picture *out_picture
) {
    if (out_picture == NULL) {
        return SSAV_ERR_INVALID_ARGUMENT;
    }
    int32_t status = decode_packet(decoder, length_prefixed_nal_units, size);
    if (status != SSAV_OK) {
        return status;
    }

    AVFrame *frame = decoder->frame;
    if (frame->format != AV_PIX_FMT_YUV420P && frame->format != AV_PIX_FMT_YUVJ420P) {
        return SSAV_ERR_CODEC_UNSUPPORTED;
    }
    int32_t chroma_width = (frame->width + 1) / 2;
    int32_t chroma_height = (frame->height + 1) / 2;
    int32_t chroma_stride = FFALIGN(chroma_width * 2, 64);
    if (chroma_height > INT32_MAX / chroma_stride) {
        return SSAV_ERR_INVALID_ARGUMENT;
    }
    int32_t chroma_size = chroma_stride * chroma_height;
    if (decoder->nv12_chroma_cap < chroma_size) {
        av_freep(&decoder->nv12_chroma);
        decoder->nv12_chroma_cap = 0;
        decoder->nv12_chroma = (uint8_t *)av_malloc((size_t)chroma_size);
        if (decoder->nv12_chroma == NULL) {
            return SSAV_ERR_OUT_OF_MEMORY;
        }
        decoder->nv12_chroma_cap = chroma_size;
    }
    for (int32_t y = 0; y < chroma_height; y++) {
        const uint8_t *u = frame->data[1] + (size_t)y * (size_t)frame->linesize[1];
        const uint8_t *v = frame->data[2] + (size_t)y * (size_t)frame->linesize[2];
        uint8_t *dst = decoder->nv12_chroma + (size_t)y * (size_t)chroma_stride;
        for (int32_t x = 0; x < chroma_width; x++) {
            dst[x * 2] = u[x];
            dst[x * 2 + 1] = v[x];
        }
    }

    out_picture->luma = frame->data[0];
    out_picture->luma_stride = frame->linesize[0];
    out_picture->chroma = decoder->nv12_chroma;
    out_picture->chroma_stride = chroma_stride;
    out_picture->width = frame->width;
    out_picture->height = frame->height;
    return SSAV_OK;
}

SSAV_API void ssav_video_decoder_destroy(SSAVVideoDecoder *decoder) {
    if (decoder == NULL) {
        return;
    }
    av_frame_free(&decoder->frame);
    av_packet_free(&decoder->pkt);
    av_buffer_unref(&decoder->pkt_buf);
    avcodec_free_context(&decoder->codec_ctx);
    av_buffer_unref(&decoder->hw_device_ctx);
    av_freep(&decoder->extradata);
    av_freep(&decoder->nv12_chroma);
    free(decoder);
}

static void extract_audio_specific_config(
    const uint8_t *cookie,
    int32_t cookie_size,
    const uint8_t **out_asc,
    int32_t *out_asc_size
) {
    *out_asc = cookie;
    *out_asc_size = cookie_size;
    if (cookie == NULL || cookie_size <= 0) {
        return;
    }
    int32_t offset = 0;
    int32_t end = cookie_size;
    if (cookie_size >= 12 &&
        cookie[4] == 'e' && cookie[5] == 's' && cookie[6] == 'd' && cookie[7] == 's') {
        offset = 12;
    } else if (cookie_size >= 5 &&
               cookie[0] == 0 && cookie[1] == 0 && cookie[2] == 0 && cookie[3] == 0 &&
               cookie[4] == 0x03) {
        offset = 4;
    }
    while (offset < end) {
        uint8_t tag = cookie[offset++];
        int32_t length = 0;
        for (int i = 0; i < 4; i++) {
            if (offset >= end) {
                return;
            }
            uint8_t b = cookie[offset++];
            length = (length << 7) | (b & 0x7f);
            if ((b & 0x80) == 0) {
                break;
            }
        }
        int32_t body = offset;
        if (length < 0 || body + length > end) {
            return;
        }
        if (tag == 0x03) {
            if (length < 3) {
                return;
            }
            uint8_t flags = cookie[body + 2];
            offset = body + 3;
            if (flags & 0x80) {
                offset += 2;
            }
            if (flags & 0x40) {
                if (offset >= body + length) {
                    return;
                }
                offset += 1 + cookie[offset];
            }
            if (flags & 0x20) {
                offset += 2;
            }
            if (offset > body + length) {
                return;
            }
            end = body + length;
        } else if (tag == 0x04) {
            if (length < 13) {
                return;
            }
            offset = body + 13;
            end = body + length;
        } else if (tag == 0x05) {
            if (length > 0) {
                *out_asc = cookie + body;
                *out_asc_size = length;
            }
            return;
        } else {
            offset = body + length;
        }
    }
}

SSAV_API int32_t ssav_audio_decoder_create(
    int32_t sample_rate,
    int32_t channels,
    const uint8_t *magic_cookie,
    int32_t magic_cookie_size,
    SSAVAudioDecoder **out_decoder
) {
    if (out_decoder == NULL) {
        return SSAV_ERR_INVALID_ARGUMENT;
    }
    *out_decoder = NULL;
    if (sample_rate < 0 || channels <= 0 || magic_cookie_size < 0 ||
        (magic_cookie_size > 0 && magic_cookie == NULL)) {
        return SSAV_ERR_INVALID_ARGUMENT;
    }

    av_log_set_level(AV_LOG_QUIET);

    const AVCodec *codec = avcodec_find_decoder(AV_CODEC_ID_AAC);
    if (codec == NULL) {
        return SSAV_ERR_CODEC_UNSUPPORTED;
    }

    SSAVAudioDecoder *dec = (SSAVAudioDecoder *)calloc(1, sizeof(SSAVAudioDecoder));
    if (dec == NULL) {
        return SSAV_ERR_OUT_OF_MEMORY;
    }
    dec->channels = channels;
    dec->codec_ctx = avcodec_alloc_context3(codec);
    dec->frame = av_frame_alloc();
    dec->pkt = av_packet_alloc();
    if (dec->codec_ctx == NULL || dec->frame == NULL || dec->pkt == NULL) {
        ssav_audio_decoder_destroy(dec);
        return SSAV_ERR_OUT_OF_MEMORY;
    }

    if (sample_rate > 0) {
        dec->codec_ctx->sample_rate = sample_rate;
    }
    av_channel_layout_default(&dec->codec_ctx->ch_layout, channels);
    dec->codec_ctx->request_sample_fmt = AV_SAMPLE_FMT_FLTP;

    const uint8_t *asc = NULL;
    int32_t asc_size = 0;
    extract_audio_specific_config(magic_cookie, magic_cookie_size, &asc, &asc_size);
    if (asc != NULL && asc_size > 0) {
        if (asc_size > INT32_MAX - AV_INPUT_BUFFER_PADDING_SIZE) {
            ssav_audio_decoder_destroy(dec);
            return SSAV_ERR_INVALID_ARGUMENT;
        }
        dec->codec_ctx->extradata = (uint8_t *)av_mallocz((size_t)asc_size + AV_INPUT_BUFFER_PADDING_SIZE);
        if (dec->codec_ctx->extradata == NULL) {
            ssav_audio_decoder_destroy(dec);
            return SSAV_ERR_OUT_OF_MEMORY;
        }
        memcpy(dec->codec_ctx->extradata, asc, (size_t)asc_size);
        dec->codec_ctx->extradata_size = asc_size;
    }

    if (avcodec_open2(dec->codec_ctx, codec, NULL) < 0) {
        ssav_audio_decoder_destroy(dec);
        return SSAV_ERR_CODEC_UNSUPPORTED;
    }

    *out_decoder = dec;
    return SSAV_OK;
}

static int32_t receive_audio_frames(SSAVAudioDecoder *dec, float *out_samples, int32_t max_frames, int32_t *total_frames) {
    for (;;) {
        int ret = avcodec_receive_frame(dec->codec_ctx, dec->frame);
        if (ret == AVERROR(EAGAIN) || ret == AVERROR_EOF) {
            return SSAV_OK;
        }
        if (ret < 0) {
            return SSAV_ERR_DECODE_FAILED;
        }

        AVFrame *frame = dec->frame;
        int32_t nb_samples = frame->nb_samples;
        int32_t src_channels = frame->ch_layout.nb_channels;
        int32_t status = SSAV_OK;
        if (frame->format != AV_SAMPLE_FMT_FLTP) {
            status = SSAV_ERR_DECODE_FAILED;
        } else if (nb_samples > max_frames - *total_frames) {
            status = SSAV_ERR_BUFFER_TOO_SMALL;
        } else if (nb_samples > 0 && src_channels > 0) {
            float *dst = out_samples + (size_t)*total_frames * (size_t)dec->channels;
            for (int32_t ch = 0; ch < dec->channels; ch++) {
                const float *plane = (const float *)frame->extended_data[FFMIN(ch, src_channels - 1)];
                for (int32_t i = 0; i < nb_samples; i++) {
                    dst[(size_t)i * (size_t)dec->channels + (size_t)ch] = plane[i];
                }
            }
            *total_frames += nb_samples;
        }
        av_frame_unref(frame);
        if (status != SSAV_OK) {
            return status;
        }
    }
}

SSAV_API int32_t ssav_audio_decoder_decode(
    SSAVAudioDecoder *decoder,
    const uint8_t *data,
    int32_t size,
    float *out_interleaved_samples,
    int32_t max_frames,
    int32_t *out_frames
) {
    if (decoder == NULL || data == NULL || out_interleaved_samples == NULL || max_frames <= 0 || out_frames == NULL) {
        return SSAV_ERR_INVALID_ARGUMENT;
    }
    *out_frames = 0;

    int32_t status = ensure_packet_buffer(&decoder->pkt_buf, &decoder->pkt_buf_cap, size);
    if (status != SSAV_OK) {
        return status;
    }
    memcpy(decoder->pkt_buf->data, data, (size_t)size);
    if (!attach_packet(decoder->pkt, decoder->pkt_buf, size)) {
        return SSAV_ERR_OUT_OF_MEMORY;
    }

    int32_t total_frames = 0;
    int ret = avcodec_send_packet(decoder->codec_ctx, decoder->pkt);
    if (ret == AVERROR(EAGAIN)) {
        status = receive_audio_frames(decoder, out_interleaved_samples, max_frames, &total_frames);
        if (status == SSAV_OK) {
            ret = avcodec_send_packet(decoder->codec_ctx, decoder->pkt);
        }
    }
    av_packet_unref(decoder->pkt);
    if (status == SSAV_OK) {
        status = ret < 0 ? SSAV_ERR_DECODE_FAILED : receive_audio_frames(decoder, out_interleaved_samples, max_frames, &total_frames);
    }
    if (status != SSAV_OK) {
        avcodec_flush_buffers(decoder->codec_ctx);
        return status;
    }
    *out_frames = total_frames;
    return SSAV_OK;
}

SSAV_API void ssav_audio_decoder_destroy(SSAVAudioDecoder *decoder) {
    if (decoder == NULL) {
        return;
    }
    av_frame_free(&decoder->frame);
    av_packet_free(&decoder->pkt);
    av_buffer_unref(&decoder->pkt_buf);
    avcodec_free_context(&decoder->codec_ctx);
    free(decoder);
}
