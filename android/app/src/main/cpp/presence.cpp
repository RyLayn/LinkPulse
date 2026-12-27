// Puente con el SDK social oficial de Discord. Publica con la cuenta conectada o, sin ella, a través de la app de Discord del móvil.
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
jmethodID onStatus = nullptr;

// RunCallbacks se llama desde Kotlin, así que estos avisos llegan en un hilo de la máquina virtual.
void status(int value, int code) {
    JNIEnv* e = nullptr;
    if (vm->GetEnv(reinterpret_cast<void**>(&e), JNI_VERSION_1_6) == JNI_OK) e->CallVoidMethod(listener, onStatus, static_cast<jint>(value), static_cast<jint>(code));
}
void token(JNIEnv* env, jstring value, bool connect) {
    const char* raw = env->GetStringUTFChars(value, nullptr); // El permiso solo lleva caracteres ASCII.
    client->UpdateToken(discordpp::AuthorizationTokenType::Bearer, raw, [connect](const discordpp::ClientResult& result) {
        if (!connect) return;
        if (result.Successful()) client->Connect(); else status(0, static_cast<int>(result.Status()));
    });
    env->ReleaseStringUTFChars(value, raw);
}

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
    onStatus = env->GetMethodID(env->GetObjectClass(self), "onNativeStatus", "(II)V");
    client = std::make_shared<discordpp::Client>();
    client->SetStatusChangedCallback([](discordpp::Client::Status s, discordpp::Client::Error, int32_t detail) { status(static_cast<int>(s), detail); });
    client->SetApplicationId(static_cast<uint64_t>(appId));
}

extern "C" JNIEXPORT void JNICALL Java_com_switch2presence_mobile_DiscordDirect_nativeUpdate(JNIEnv* env, jobject, jbyteArray game, jbyteArray platform, jbyteArray detail, jbyteArray cover, jbyteArray page, jbyteArray label, jlong startMillis) {
    if (!client) return;
    discordpp::Activity activity;
    activity.SetType(discordpp::ActivityTypes::Playing);
    const auto title = text(env, game);
    activity.SetName(title);
    if (platform != nullptr) activity.SetDetails(text(env, platform));
    if (detail != nullptr) activity.SetState(text(env, detail));
    if (startMillis > 0) {
        discordpp::ActivityTimestamps timestamps;
        timestamps.SetStart(static_cast<uint64_t>(startMillis));
        activity.SetTimestamps(timestamps);
    }
    if (page != nullptr) {
        discordpp::ActivityButton button;
        button.SetLabel(text(env, label));
        button.SetUrl(text(env, page));
        activity.AddButton(button);
    }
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

extern "C" JNIEXPORT void JNICALL Java_com_switch2presence_mobile_DiscordDirect_nativeConnect(JNIEnv* env, jobject, jstring value) { if (client) token(env, value, true); }
extern "C" JNIEXPORT void JNICALL Java_com_switch2presence_mobile_DiscordDirect_nativeRenew(JNIEnv* env, jobject, jstring value) { if (client) token(env, value, false); }
extern "C" JNIEXPORT void JNICALL Java_com_switch2presence_mobile_DiscordDirect_nativeDisconnect(JNIEnv*, jobject) { if (client) client->Disconnect(); }

extern "C" JNIEXPORT void JNICALL Java_com_switch2presence_mobile_DiscordDirect_nativeClear(JNIEnv*, jobject) {
    if (client) client->ClearRichPresence();
}

extern "C" JNIEXPORT void JNICALL Java_com_switch2presence_mobile_DiscordDirect_nativePump(JNIEnv*, jobject) { discordpp::RunCallbacks(); }
