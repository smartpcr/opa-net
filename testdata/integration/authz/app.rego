# Application authorization policy for suite 28: the stage-h6 cases AUTH-001, -002, -004, -005, -007 and -011 query it,
# AUTH-013 and -014 build it, and the decision cases AUTH-008..-012 share it. Authored in this repository.
# It combines role-based access (roles assigned to the user and roles granted through their groups), resource
# ownership and attribute checks (department and clearance for a classified resource) with explicit denials that take
# precedence over every grant: a missing or unknown identity, a blocked user and cross-tenant access (including a
# resource or user with no tenant, which is never treated as matching).
#
# Query data.app.authz.allow for a boolean (false by default), or data.app.authz.decision for
# {"allow": <bool>, "reasons": [<every denial message, sorted>]}. The input is
# {"user", "action", "resource": {"type", "tenant", "id"?, "owner"?, "department"?, "classification"?}}.
# Users, roles, groups and permissions come from data.json, mounted at the data root.
package app.authz

default allow := false

allow if {
	count(deny) == 0
	permitted
	attributes_permit
}

decision := {"allow": allow, "reasons": sort(deny)}

user := data.users[input.user]

deny contains "missing identity" if not input.user

deny contains msg if {
	not user
	msg := sprintf("unknown user %q", [input.user])
}

deny contains msg if {
	input.user in data.blocked
	msg := sprintf("user %q is blocked", [input.user])
}

# Fails closed: a resource or user without a tenant is denied, since its tenant cannot be shown to match.
deny contains "cross-tenant access" if {
	user
	not same_tenant
}

same_tenant if input.resource.tenant == user.tenant

# The roles assigned to the user directly and through every group they belong to.
roles contains role if {
	some role in object.get(data.user_roles, input.user, [])
}

roles contains role if {
	some group, members in data.groups
	input.user in members
	some role in object.get(data.group_roles, group, [])
}

permission := sprintf("%s:%s", [input.resource.type, input.action])

permitted if {
	some role in roles
	permission in object.get(data.role_permissions, role, [])
}

# The owner of a resource may act on it without a role that grants the action.
permitted if {
	input.resource.owner == input.user
	input.action in data.owner_actions
}

attributes_permit if not input.resource.classification

# A classified resource needs the user's department and at least the clearance its classification requires.
attributes_permit if {
	user.department == input.resource.department
	user.clearance >= data.clearance_levels[input.resource.classification]
}
