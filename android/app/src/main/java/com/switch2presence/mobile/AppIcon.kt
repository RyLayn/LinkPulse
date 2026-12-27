package com.switch2presence.mobile

import android.content.ComponentName
import android.content.Context
import android.content.pm.PackageManager

/** Iconos de la app. Cada uno es un alias del manifiesto y solo uno está activo. */
enum class AppIcon(private val es: String, private val alias: String, val image: Int) {
    CLASSIC("LinkPulse", "MainActivity", R.mipmap.ic_launcher), LIGHT("Claro", "IconClaro", R.mipmap.ic_launcher_claro), RED("Rojo", "IconRojo", R.mipmap.ic_launcher_rojo),
    NEON("Neón", "IconNeon", R.mipmap.ic_launcher_neon), PURPLE("Morado", "IconMorado", R.mipmap.ic_launcher_morado), BLACK("Negro", "IconNegro", R.mipmap.ic_launcher_negro);
    val label get() = tr(es)

    companion object {
        /** Escrito tal cual: al optimizar la app, las clases cambian de paquete y los alias del manifiesto no. */
        private const val NAMES = "com.switch2presence.mobile."
        /** Al salir de la app: algunos móviles la cierran si se cambia con ella delante. Primero se activa el nuevo: nunca debe quedarse sin icono. */
        fun apply(context: Context, wanted: AppIcon) {
            val packages = context.packageManager
            fun name(i: AppIcon) = ComponentName(context.packageName, NAMES + i.alias)
            fun on(i: AppIcon) = when (packages.getComponentEnabledSetting(name(i))) { PackageManager.COMPONENT_ENABLED_STATE_ENABLED -> true; PackageManager.COMPONENT_ENABLED_STATE_DEFAULT -> i == CLASSIC; else -> false }
            fun set(i: AppIcon, state: Boolean) { if (on(i) != state) packages.setComponentEnabledSetting(name(i), if (state) PackageManager.COMPONENT_ENABLED_STATE_ENABLED else PackageManager.COMPONENT_ENABLED_STATE_DISABLED, PackageManager.DONT_KILL_APP) }
            set(wanted, true)
            entries.filter { it != wanted }.forEach { set(it, false) }
        }
    }
}
