package com.switch2presence.mobile

import org.junit.Assert.*
import org.junit.Test
import java.io.IOException

class AccountTest {
    private val a = LoginAttempt.create("123456789012345678")

    @Test fun pideSoloPresenciaYUsaPkce() {
        assertTrue(a.url.startsWith("https://discord.com/oauth2/authorize?"))
        assertTrue("scope=openid+sdk.social_layer_presence&" in a.url)
        assertTrue("code_challenge_method=S256" in a.url)
        assertFalse(a.verifier in a.url)
        assertTrue(a.verifier.length in 43..128)
        assertNotEquals(a.state, LoginAttempt.create("1").state)
    }

    @Test fun soloAceptaLaRespuestaDeEsteInicio() {
        assertEquals("ab c", a.readCode("${a.redirect}?code=ab%20c&state=${a.state}"))
        assertNull(a.readCode("${a.redirect}?error=access_denied&state=${a.state}"))
        for (bad in listOf("${a.redirect}?code=x&state=otro", "${a.redirect}?code=x", "${a.redirect}?state=${a.state}", "https://malo.net/?code=x&state=${a.state}")) assertThrows(IOException::class.java) { a.readCode(bad) }
    }
}
