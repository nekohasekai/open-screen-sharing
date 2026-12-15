package io.nekohasekai.screensharing.model

import android.util.Log
import androidx.compose.runtime.mutableStateOf
import io.nekohasekai.screensharing.App
import io.nekohasekai.screensharing.R
import io.nekohasekai.screensharing.app.StorageNotice
import kotlinx.serialization.KSerializer
import kotlinx.serialization.json.Json
import kotlinx.serialization.serializer
import kotlin.properties.ReadWriteProperty
import kotlin.reflect.KProperty

object PreferenceStore {
    private val json = Json { ignoreUnknownKeys = true }

    private val preferences get() = AppDatabase.shared.preferences()

    inline fun <reified T> value(name: String): T? = value(name, serializer<T>())

    fun <T> value(name: String, serializer: KSerializer<T>): T? {
        val item = try {
            preferences.get(name)
        } catch (error: Exception) {
            StorageNotice.report(App.instance.getString(R.string.model_load_failed), error)
            return null
        } ?: return null
        return try {
            json.decodeFromString(serializer, item.data)
        } catch (error: Exception) {
            Log.e(StorageNotice.TAG, "remove unreadable preference $name", error)
            remove(name)
            null
        }
    }

    inline fun <reified T> set(name: String, value: T) = set(name, value, serializer<T>())

    fun <T> set(name: String, value: T, serializer: KSerializer<T>) {
        try {
            preferences.save(Preference(name, json.encodeToString(serializer, value)))
        } catch (error: Exception) {
            StorageNotice.report(App.instance.getString(R.string.save_failed), error)
        }
    }

    fun remove(name: String) {
        try {
            preferences.delete(name)
        } catch (error: Exception) {
            StorageNotice.report(App.instance.getString(R.string.save_failed), error)
        }
    }
}

class Persisted<T>(private val name: String, private val serializer: KSerializer<T>, initial: T) : ReadWriteProperty<Any, T> {
    private val state = mutableStateOf(PreferenceStore.value(name, serializer) ?: initial)

    override fun getValue(thisRef: Any, property: KProperty<*>): T = state.value

    override fun setValue(thisRef: Any, property: KProperty<*>, value: T) {
        state.value = value
        PreferenceStore.set(name, value, serializer)
    }
}
