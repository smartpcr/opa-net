# CI/CD deployment gate (suite 28, AUTH-033). Authored in this repository.
#
# input is a deployment request {"environment": ..., "approvals": [...]}. deny holds one message when the
# environment needs more approvals than the request carries; an environment without an entry needs none.
package cicd

required_approvals := {"prod": 1}

deny contains msg if {
	required := required_approvals[input.environment]
	count(object.get(input, "approvals", [])) < required
	msg := sprintf("deployment to %s requires %d approval", [input.environment, required])
}
