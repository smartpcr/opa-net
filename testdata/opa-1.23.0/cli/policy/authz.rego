package authz

# Deliberately not `opa fmt`-clean so the fmt golden shows a real rewrite.
default allow := false
allow if {
    input.user.role == "admin"
}
allow if { input.method == "GET"
  input.path[0] == "public" }

reasons contains msg if { not allow; msg := sprintf("denied: %s %s", [input.method, concat("/", input.path)]) }
