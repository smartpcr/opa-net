# Differential policy (A6): in Rego v2, `_` introduced inside an `and` operand is an unsafe variable.
# The golden records OPA's compile error (exit code and message text).
package diff.v2unsafe

import rego.v2

p if {
	input.t and input.roles[_] == "admin"
}
