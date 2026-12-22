// Puente con el SDK social oficial de Discord. Publica por RPC en la app de Discord del móvil: sin inicio de sesión ni token.
#define DISCORDPP_IMPLEMENTATION
#include <discordpp.h>
#include <jni.h>
#include <memory>
#include <string>

namespace {
std::shared_ptr<discordpp::Client> client;
JavaVM* vm = nullptr;
jobject listener = nullptr;
jmethodID onResult = nullptr;

// GetByteArrayRegion en lugar de GetStringUTFChars: JNI usa UTF-8 modificado y estropearía algunos símbolos.
std::string text(JNIEnv* env, jbyteArray bytes) {
    std::string s(static_cast<size_t>(env->GetArrayLength(bytes)), '\0');
    env->GetByteArrayRegion(bytes, 0, static_cast<jsize>(s.size()), reinterpret_cast<jbyte*>(s.data()));
    return s;
}
}  // namespace

extern "C" JNIEXPORT void JNICALL Java_com_switch2presence_mobile_DiscordDirect_nativeInit(JNIEnv* env, jobject self, jlong appId) {
    if (client) return;
    env->GetJavaVM(&vm);
    listener = env->NewGlobalRef(self);
    onResult = env->GetMethodID(env->GetObjectClass(self), "onNativeResult", "(Z)V");
    client = std::make_shared<discordpp::Client>();
    client->SetApplicationId(static_cast<uint64_t>(appId));
}

extern "C" JNIEXPORT void JNICALL Java_com_switch2presence_mobile_DiscordDirect_nativeUpdate(JNIEnv* env, jobject, jbyteArray game, jbyteArray platform, jbyteArray cover, jlong startMillis) {
    if (!client) return;
    discordpp::Activity activity;
    activity.SetType(discordpp::ActivityTypes::Playing);
    const auto title = text(env, game);
    activity.SetName(title);
    activity.SetDetails(text(env, platform));
    discordpp::ActivityTimestamps timestamps;
    timestamps.SetStart(static_cast<uint64_t>(startMillis));
    activity.SetTimestamps(timestamps);
    if (cover != nullptr) {
        discordpp::ActivityAssets assets;
        assets.SetLargeImage(text(env, cover));
        assets.SetLargeText(title);
        activity.SetAssets(assets);
    }
    client->UpdateRichPresence(activity, [](const discordpp::ClientResult& result) {
        // RunCallbacks se llama desde Kotlin, así que este hilo ya pertenece a la máquina virtual.
        JNIEnv* e = nullptr;
        if (vm->GetEnv(reinterpret_cast<void**>(&e), JNI_VERSION_1_6) == JNI_OK) e->CallVoidMethod(listener, onResult, static_cast<jboolean>(result.Successful()));
    });
}

extern "C" JNIEXPORT void JNICALL Java_com_switch2presence_mobile_DiscordDirect_nativeClear(JNIEnv*, jobject) {
    if (client) client->ClearRichPresence();
}

extern "C" JNIEXPORT void JNICALL Java_com_switch2presence_mobile_DiscordDirect_nativePump(JNIEnv*, jobject) { discordpp::RunCallbacks(); }
