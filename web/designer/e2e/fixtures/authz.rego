package authz

import rego.v2

allow if input.user.admin == true or not (input.user.suspended == true or input.user.locked == true)
