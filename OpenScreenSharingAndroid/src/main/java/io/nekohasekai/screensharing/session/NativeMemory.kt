package io.nekohasekai.screensharing.session

import java.nio.ByteBuffer

object NativeMemory {
    init {
        System.loadLibrary("sharing")
    }

    @JvmStatic
    external fun address(buffer: ByteBuffer): Long
}
