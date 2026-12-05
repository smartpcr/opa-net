package roles

import rego.v2

allow if {
    input.user.role == "admin"
    input.method == "GET" or input.method == "HEAD"
}

audit if not { input.user.internal }
