# Terraform plan checks (suite 28, AUTH-032). Authored in this repository.
#
# input is the JSON of `terraform show -json <plan>`. deny holds one message per aws_s3_bucket the plan creates or
# updates with a public canned ACL.
package terraform

public_acls := {"public-read", "public-read-write"}

deny contains msg if {
	some resource in input.resource_changes
	resource.type == "aws_s3_bucket"
	some action in resource.change.actions
	action in {"create", "update"}
	resource.change.after.acl in public_acls
	msg := sprintf("%s must not be public", [resource.address])
}
