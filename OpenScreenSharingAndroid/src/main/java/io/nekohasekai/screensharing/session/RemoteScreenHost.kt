package io.nekohasekai.screensharing.session

interface RemoteScreenHost {
    fun backgroundStateDidChange()

    fun imageSizeDidChange()

    fun applyScale(scale: ScaleMode)

    fun ringBell()

    fun forgetTypedText()

    fun setKeyboardVisible(visible: Boolean)
}
